using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.SemanticKernel;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Security;

public sealed class HumanApprovalFilter(
    InMemoryOrderDatabase database,
    IEnumerable<IPolicyContextProvider> contextProviders,
    IHttpContextAccessor httpContextAccessor) : IFunctionInvocationFilter
{
    public static readonly ConcurrentDictionary<string, PendingApprovalAction> PendingApprovals = new();

    // Keyed as "{TargetEntityId}:{FunctionName}:{Amount:F2}" and consumed once via TryRemove
    public static readonly ConcurrentDictionary<string, bool> ApprovedExecutions = new(StringComparer.OrdinalIgnoreCase);

    public async Task OnFunctionInvocationAsync(
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, Task> next)
    {
        var rules = await database.GetRulesForToolAsync(context.Function.Name);
        if (rules.Count == 0)
        {
            await next(context);
            return;
        }

        var user = httpContextAccessor.HttpContext?.User;
        var dailyLimit = decimal.TryParse(
            user?.FindFirstValue(RoleClaimsTransformation.ApprovalLimitClaimType),
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out var parsedLimit) ? parsedLimit : 100m;

        var operatorCtx = new OperatorContext(
            Email: user?.FindFirstValue(ClaimTypes.Email) ?? user?.Identity?.Name ?? "local-operator",
            Role: user?.FindFirstValue(ClaimTypes.Role) ?? "SupportAgent",
            DailyApprovalLimit: dailyLimit
        );

        var envelope = new PolicyEvaluationEnvelope(
            Operator: operatorCtx,
            Args: context.Arguments.ToDictionary(k => k.Key, v => PolicyExpressionEvaluator.UnwrapValue(v.Value))
        );

        foreach (var provider in contextProviders.Where(p => p.CanHandle(context)))
        {
            envelope = await provider.EnrichAsync(envelope, context);
        }

        var targetId = envelope.Args.TryGetValue("orderId", out var oid)
            ? oid?.ToString()?.Trim() ?? "N/A"
            : "N/A";

        if (envelope.Args.ContainsKey("orderId") && envelope.Order is null)
        {
            context.Result = new FunctionResult(context.Function, $"ERROR: Order '{targetId}' does not exist.");
            return;
        }

        var violatedRule = rules
            .OrderBy(r => r.Outcome.Equals("AutoBlock", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(r => r.Priority)
            .FirstOrDefault(r => PolicyExpressionEvaluator.Evaluate(r.ConditionExpression, envelope));

        // 1. Hard invariants (AutoBlock) can NEVER be bypassed by human approval
        if (violatedRule is not null &&
            violatedRule.Outcome.Equals("AutoBlock", StringComparison.OrdinalIgnoreCase))
        {
            await database.WriteAuditLogAsync(
                operatorCtx.Email,
                operatorCtx.Role,
                "POLICY_AUTOBLOCK",
                targetId,
                violatedRule.RuleCode,
                violatedRule.PolicySummary);

            context.Result = new FunctionResult(
                context.Function,
                $"POLICY_BLOCKED [{violatedRule.RuleCode}]: {violatedRule.PolicySummary} (Escalate to {violatedRule.ApproverRole})."
            );
            return;
        }

        // 2. Single-use, amount-bound approval check
        var amount = envelope.Args.TryGetValue("amount", out var amt) && amt is not null
            ? Convert.ToDecimal(amt, CultureInfo.InvariantCulture)
            : 0m;
        var approvalKey = $"{targetId}:{context.Function.Name}:{amount:F2}";

        if (violatedRule is null || ApprovedExecutions.TryRemove(approvalKey, out _))
        {
            await next(context);
            return;
        }

        // 3. Create HITL approval ticket
        var reason = envelope.Args.TryGetValue("reason", out var rsn)
            ? rsn?.ToString() ?? "Customer request"
            : "Customer request";

        var approvalId = $"APR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var pendingAction = new PendingApprovalAction(
            ApprovalId: approvalId,
            FunctionName: context.Function.Name,
            TargetEntityId: targetId,
            Amount: amount,
            RequiredApproverRole: violatedRule.ApproverRole,
            Reason: $"[{violatedRule.RuleCode} -> {violatedRule.ApproverRole}] {violatedRule.PolicySummary} ({reason})",
            RequestedAtUtc: DateTime.UtcNow
        );

        PendingApprovals[approvalId] = pendingAction;

        await database.WriteAuditLogAsync(
            operatorCtx.Email,
            operatorCtx.Role,
            "HITL_APPROVAL_REQUESTED",
            targetId,
            approvalId,
            $"Rule {violatedRule.RuleCode} triggered for ${amount:F2}; requires {violatedRule.ApproverRole}.");

        context.Result = new FunctionResult(
            context.Function,
            $"APPROVAL_REQUIRED: Triggered rule {violatedRule.RuleCode} ({violatedRule.PolicySummary}). " +
            $"Requires {violatedRule.ApproverRole} sign-off. Approval ID: {approvalId}."
        );
    }
}

public static class PolicyExpressionEvaluator
{
    public static object? UnwrapValue(object? raw)
    {
        if (raw is not JsonElement je) return raw;

        return je.ValueKind switch
        {
            JsonValueKind.String => je.GetString(),
            JsonValueKind.Number => je.TryGetDecimal(out var dec) ? dec : je.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    public static bool Evaluate(string expression, PolicyEvaluationEnvelope env)
    {
        if (string.IsNullOrWhiteSpace(expression)) return false;

        var clauses = expression.Split("&&", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var clause in clauses)
        {
            if (!EvaluateSingleClause(clause, env))
                return false;
        }
        return true;
    }

    private static bool EvaluateSingleClause(string clause, PolicyEvaluationEnvelope env)
    {
        string[] operators = ["==", "!=", ">=", "<=", ">", "<", " contains "];
        foreach (var op in operators)
        {
            var idx = clause.IndexOf(op, StringComparison.OrdinalIgnoreCase);
            if (idx <= 0) continue;

            var leftToken = clause[..idx].Trim();
            var rightToken = clause[(idx + op.Length)..].Trim();

            var leftVal = ResolveValue(leftToken, env);
            var rightVal = ResolveValue(rightToken, env);

            if (leftVal is null || rightVal is null) return false;

            return op.Trim().ToLowerInvariant() switch
            {
                "==" => CompareEqual(leftVal, rightVal),
                "!=" => !CompareEqual(leftVal, rightVal),
                ">" => ToDecimal(leftVal) > ToDecimal(rightVal),
                "<" => ToDecimal(leftVal) < ToDecimal(rightVal),
                ">=" => ToDecimal(leftVal) >= ToDecimal(rightVal),
                "<=" => ToDecimal(leftVal) <= ToDecimal(rightVal),
                "contains" => leftVal is IEnumerable<string> list
                    ? list.Contains(rightVal.ToString()!, StringComparer.OrdinalIgnoreCase)
                    : leftVal.ToString()!.Contains(rightVal.ToString()!, StringComparison.OrdinalIgnoreCase),
                _ => false
            };
        }
        return false;
    }

    private static object? ResolveValue(string token, PolicyEvaluationEnvelope env)
    {
        if ((token.StartsWith('"') && token.EndsWith('"')) || (token.StartsWith('\'') && token.EndsWith('\'')))
            return token[1..^1];

        if (bool.TryParse(token, out var boolLit))
            return boolLit;

        if (decimal.TryParse(token, NumberStyles.Any, CultureInfo.InvariantCulture, out var numLit))
            return numLit;

        return token switch
        {
            "Operator.Email" => env.Operator.Email,
            "Operator.Role" => env.Operator.Role,
            "Operator.DailyApprovalLimit" => env.Operator.DailyApprovalLimit,

            "Order.OrderId" => env.Order?.OrderId,
            "Order.Status" => env.Order?.Status,
            "Order.CalculatedTotal" => env.Order?.CalculatedTotal,
            "Order.HasFragileItems" => env.Order?.HasFragileItems,
            "Order.Categories" => env.Order?.Categories,

            "Customer.CustomerId" => env.Customer?.CustomerId,
            "Customer.Tier" => env.Customer?.Tier,
            "Customer.RefundsLast90Days" => env.Customer?.RefundsLast90Days,
            "Customer.IsAccountFlagged" => env.Customer?.IsAccountFlagged,

            "Supplier.SupplierId" => env.Supplier?.SupplierId,
            "Supplier.Country" => env.Supplier?.Country,
            "Supplier.Rating" => env.Supplier?.Rating,
            "Supplier.ActiveProductCount" => env.Supplier?.ActiveProductCount,

            _ when token.StartsWith("Args.", StringComparison.OrdinalIgnoreCase)
                => env.Args.TryGetValue(token[5..], out var argVal) ? UnwrapValue(argVal) : null,

            _ => null
        };
    }

    private static bool CompareEqual(object left, object right)
    {
        if (left is bool lb && right is bool rb) return lb == rb;
        if (IsNumeric(left) && IsNumeric(right)) return ToDecimal(left) == ToDecimal(right);
        return string.Equals(left.ToString(), right.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsNumeric(object val)
        => val is byte or short or int or long or float or double or decimal;

    private static decimal ToDecimal(object val)
        => Convert.ToDecimal(val, CultureInfo.InvariantCulture);
}
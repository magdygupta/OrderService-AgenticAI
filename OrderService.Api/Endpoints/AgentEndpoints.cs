using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.SemanticKernel.ChatCompletion;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;
using OrderService.Api.AgenticAI.Orchestration;
using OrderService.Api.AgenticAI.Security;

namespace OrderService.Api.Endpoints;

public static class AgentEndpoints
{
    public static IEndpointRouteBuilder MapAgentEndpoints(
        this IEndpointRouteBuilder endpoints,
        ConcurrentDictionary<string, ChatHistory> sessions)
    {
        endpoints.MapPost("/api/agent/chat", async (
            AgentChatRequest request,
            MultiAgentOrchestrator orchestrator,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            var operatorName = user.FindFirstValue(ClaimTypes.Name) ?? "Authorized Operator";
            var sessionKey = $"{user.FindFirstValue(ClaimTypes.NameIdentifier)}:{request.SessionId}";
            var history = sessions.GetOrAdd(sessionKey, _ => []);

            try
            {
                var result = await orchestrator.ExecuteAsync(request.SessionId, request.UserMessage, operatorName, history, ct);
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Problem(title: "Multi-Agent Orchestration Error", detail: ex.Message);
            }
        }).RequireAuthorization();

        endpoints.MapGet("/api/agent/approvals", () =>
            Results.Ok(HumanApprovalFilter.PendingApprovals.Values.OrderByDescending(p => p.RequestedAtUtc)))
            .RequireAuthorization();

        endpoints.MapPost("/api/agent/approve/{approvalId}", async (
            string approvalId,
            ClaimsPrincipal user,
            InMemoryOrderDatabase db) =>
        {
            if (!HumanApprovalFilter.PendingApprovals.TryGetValue(approvalId.Trim(), out var action))
                return Results.NotFound(new { Message = $"Approval ID '{approvalId}' not found." });

            if (action.IsApproved)
                return Results.BadRequest(new { Message = $"Approval ID '{approvalId}' was already approved." });

            var currentRole = user.FindFirstValue(ClaimTypes.Role) ?? "SupportAgent";
            var currentEmail = user.FindFirstValue(ClaimTypes.Email) ?? "unknown";

            var isAuthorizedApprover =
                string.Equals(currentRole, action.RequiredApproverRole, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase);

            if (!isAuthorizedApprover)
            {
                return Results.Json(
                    new
                    {
                        Message = $"Forbidden: Ticket {approvalId} requires '{action.RequiredApproverRole}' sign-off, but your current role is '{currentRole}'."
                    },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var approvalKey = $"{action.TargetEntityId}:{action.FunctionName}:{action.Amount:F2}";
            HumanApprovalFilter.ApprovedExecutions[approvalKey] = true;

            var approvedAction = action with { IsApproved = true, ApprovedByEmail = currentEmail };
            HumanApprovalFilter.PendingApprovals[approvalId.Trim()] = approvedAction;

            await db.WriteAuditLogAsync(
                currentEmail,
                currentRole,
                "HITL_APPROVED",
                action.TargetEntityId,
                approvalId,
                $"Approved {action.FunctionName} for ${action.Amount:F2}.");

            return Results.Ok(new
            {
                Message = $"{currentRole} ({currentEmail}) approved {approvalId} for {action.TargetEntityId} (${action.Amount:F2}).",
                ApprovedAction = approvedAction
            });
        }).RequireAuthorization();

        return endpoints;
    }
}

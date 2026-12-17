using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.SemanticKernel;
using OrderService.Api.AgenticAI.Database;

namespace OrderService.Api.AgenticAI.Plugins;

public sealed class OrderToolsPlugin(
    InMemoryOrderDatabase database,
    PiiMaskingService maskingService,
    IHttpContextAccessor httpContextAccessor)
{
    [KernelFunction("get_order_details")]
    [Description("Retrieves live order details, customer tier, account risk flag, fragile status, categories, and net total.")]
    public async Task<string> GetOrderDetailsAsync(
        [Description("The order ID, e.g. ORD-1002")] string orderId)
    {
        var order = await database.GetOrderContextAsync(orderId);
        if (order is null)
            return $"Order '{orderId}' was not found.";

        var customer = maskingService.MaskDto(
            await database.GetCustomerContextByOrderAsync(orderId));

        var payload = JsonSerializer.Serialize(new { Order = order, Customer = customer });
        return $"<database_records>\n{payload}\n</database_records>";
    }

    [KernelFunction("search_policies")]
    [Description("Searches active company refund and governance rules in PolicyRules. Call ONLY when evaluating eligibility for a refund, return, or exception.")]
    public async Task<string> SearchPoliciesAsync(
        [Description("Optional keyword such as 'VIP', 'Standard', 'Electronics', 'fragile', or 'flagged'")] string? keyword = null)
    {
        var policies = await database.SearchPoliciesAsync(keyword);
        var payload = JsonSerializer.Serialize(policies);
        return $"<database_records>\n{payload}\n</database_records>";
    }

    [KernelFunction("execute_refund")]
    [Description("Executes a customer refund and marks the order as Refunded in the database.")]
    public async Task<string> ExecuteRefundAsync(
        [Description("The order ID to refund")] string orderId,
        [Description("The refund amount in USD")] decimal amount,
        [Description("The reason for the refund")] string reason)
    {
        var updated = await database.TryMarkOrderRefundedAsync(orderId);
        if (!updated)
            return $"CONFLICT: Order '{orderId}' could not be refunded because it is already marked 'Refunded' or does not exist.";

        var user = httpContextAccessor.HttpContext?.User;
        await database.WriteAuditLogAsync(
            user?.FindFirstValue(ClaimTypes.Email) ?? "unknown",
            user?.FindFirstValue(ClaimTypes.Role) ?? "SupportAgent",
            "REFUND_EXECUTED",
            orderId.Trim(),
            $"${amount:F2}",
            reason);

        return $"SUCCESS: Refund of ${amount:F2} processed for order {orderId} and status updated to 'Refunded'. Reason: {reason}";
    }
}
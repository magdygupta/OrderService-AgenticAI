using Microsoft.SemanticKernel;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Services;

public sealed class OrderContextProvider(InMemoryOrderDatabase database) : IPolicyContextProvider
{
    public bool CanHandle(FunctionInvocationContext context)
        => context.Arguments.ContainsKey("orderId");

    public async Task<PolicyEvaluationEnvelope> EnrichAsync(
        PolicyEvaluationEnvelope envelope,
        FunctionInvocationContext context)
    {
        var orderId = context.Arguments["orderId"]?.ToString()?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(orderId))
            return envelope;

        var order = await database.GetOrderContextAsync(orderId);
        var customer = order is not null
            ? await database.GetCustomerContextByOrderAsync(orderId)
            : null;

        return envelope with { Order = order, Customer = customer };
    }
}

public sealed class SupplierContextProvider(InMemoryOrderDatabase database) : IPolicyContextProvider
{
    public bool CanHandle(FunctionInvocationContext context)
        => context.Arguments.ContainsKey("supplierId");

    public async Task<PolicyEvaluationEnvelope> EnrichAsync(
        PolicyEvaluationEnvelope envelope,
        FunctionInvocationContext context)
    {
        if (!int.TryParse(context.Arguments["supplierId"]?.ToString(), out var supplierId))
            return envelope;

        var supplier = await database.GetSupplierContextAsync(supplierId);
        return envelope with { Supplier = supplier };
    }
}
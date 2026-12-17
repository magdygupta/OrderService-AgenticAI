namespace OrderService.Api.AgenticAI.Models;

public record PolicyEvaluationEnvelope(
    OperatorContext Operator,
    IReadOnlyDictionary<string, object?> Args,
    OrderContext? Order = null,
    CustomerContext? Customer = null,
    SupplierContext? Supplier = null);

namespace OrderService.Api.AgenticAI.Models;

public record OrderContext(
    string OrderId,
    string Status,
    decimal CalculatedTotal,
    bool HasFragileItems,
    List<string> Categories);

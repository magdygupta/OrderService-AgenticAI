namespace OrderService.Api.AgenticAI.Models;

public record OrderRecord(
    string OrderId,
    string CustomerName,
    string Status,
    decimal TotalAmount,
    DateTime OrderDateUtc,
    bool IsFragileItem);

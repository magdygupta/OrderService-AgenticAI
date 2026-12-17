namespace OrderService.Api.AgenticAI.Models;

public record OperatorContext(
    string Email,
    string Role,
    decimal DailyApprovalLimit);

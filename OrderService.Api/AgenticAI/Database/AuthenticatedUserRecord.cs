namespace OrderService.Api.AgenticAI.Database;

public record AuthenticatedUserRecord(
    int UserId,
    string Email,
    string FullName,
    string Role,
    decimal DailyApprovalLimit);

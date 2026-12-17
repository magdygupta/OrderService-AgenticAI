namespace OrderService.Api.AgenticAI.Database;

public record UserRoleAssignment(
    string Email,
    string Role,
    decimal DailyApprovalLimit);

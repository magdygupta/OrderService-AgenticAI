namespace OrderService.Api.AgenticAI.Models;

public record PendingApprovalAction(
    string ApprovalId,
    string FunctionName,
    string TargetEntityId,
    decimal Amount,
    string RequiredApproverRole,
    string Reason,
    DateTime RequestedAtUtc,
    bool IsApproved = false,
    string? ApprovedByEmail = null);

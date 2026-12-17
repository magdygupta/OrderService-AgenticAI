namespace OrderService.Api.AgenticAI.Models;

public record AgentChatResponse(
    string SessionId,
    string Reply,
    bool RequiresHumanApproval,
    PendingApprovalAction? PendingAction = null);

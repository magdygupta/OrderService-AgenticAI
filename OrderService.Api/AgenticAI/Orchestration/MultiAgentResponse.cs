using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Orchestration;

public record MultiAgentResponse(
    string SessionId,
    string Reply,
    string RouteTaken,
    bool RequiresHumanApproval,
    PendingApprovalAction? PendingAction,
    List<AgentStepTrace> ExecutionTrace);

namespace OrderService.Api.AgenticAI.Orchestration;

public record AgentStepTrace(string AgentName, string ActionSummary, long ElapsedMs);

namespace OrderService.Api.AgenticAI.Models;

public record AgentChatRequest(
    string SessionId,
    string UserMessage);

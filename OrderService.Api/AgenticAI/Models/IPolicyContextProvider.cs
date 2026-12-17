using Microsoft.SemanticKernel;

namespace OrderService.Api.AgenticAI.Models;

public interface IPolicyContextProvider
{
    bool CanHandle(FunctionInvocationContext context);
    Task<PolicyEvaluationEnvelope> EnrichAsync(
        PolicyEvaluationEnvelope envelope,
        FunctionInvocationContext context);
}

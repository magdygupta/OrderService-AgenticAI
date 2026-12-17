namespace OrderService.Api.AgenticAI.Models;

public record PolicyRuleRecord(
    string RuleCode,
    string TargetToolName,
    int Priority,
    string ConditionExpression,
    string Outcome,
    string ApproverRole,
    string PolicySummary);

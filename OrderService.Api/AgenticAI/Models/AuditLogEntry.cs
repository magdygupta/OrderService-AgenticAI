namespace OrderService.Api.AgenticAI.Models;

public record AuditLogEntry(
    int LogId,
    string TimestampUtc,
    string OperatorEmail,
    string OperatorRole,
    string EventType,
    string TargetEntity,
    string Outcome,
    string Details);

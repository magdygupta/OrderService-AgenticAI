using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task WriteAuditLogAsync(
        string operatorEmail,
        string operatorRole,
        string eventType,
        string targetEntity,
        string outcome,
        string details)
    {
        await using var conn = new SqliteConnection(WriteConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AuditLogs (TimestampUtc, OperatorEmail, OperatorRole, EventType, TargetEntity, Outcome, Details)
            VALUES (@ts, @email, @role, @type, @target, @outcome, @details)
            """;
        cmd.Parameters.AddWithValue("@ts", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@email", operatorEmail);
        cmd.Parameters.AddWithValue("@role", operatorRole);
        cmd.Parameters.AddWithValue("@type", eventType);
        cmd.Parameters.AddWithValue("@target", targetEntity);
        cmd.Parameters.AddWithValue("@outcome", outcome);
        cmd.Parameters.AddWithValue("@details", details);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<AuditLogEntry>> GetRecentAuditLogsAsync(int limit = 25)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT LogId, TimestampUtc, OperatorEmail, OperatorRole, EventType, TargetEntity, Outcome, Details
            FROM AuditLogs
            ORDER BY LogId DESC
            LIMIT @limit
            """;
        cmd.Parameters.AddWithValue("@limit", limit);

        var logs = new List<AuditLogEntry>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            logs.Add(new AuditLogEntry(
                LogId: reader.GetInt32(0),
                TimestampUtc: reader.GetString(1),
                OperatorEmail: reader.GetString(2),
                OperatorRole: reader.GetString(3),
                EventType: reader.GetString(4),
                TargetEntity: reader.GetString(5),
                Outcome: reader.GetString(6),
                Details: reader.GetString(7)
            ));
        }
        return logs;
    }
}

using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task<List<PolicyRuleRecord>> GetRulesForToolAsync(string toolName)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT RuleCode, TargetToolName, Priority, ConditionExpression,
                   Outcome, ApproverRole, PolicySummary
            FROM PolicyRules
            WHERE TargetToolName = @toolName AND IsActive = 1
            ORDER BY Priority ASC
            """;
        cmd.Parameters.AddWithValue("@toolName", toolName);

        var rules = new List<PolicyRuleRecord>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rules.Add(new PolicyRuleRecord(
                RuleCode: reader.GetString(0),
                TargetToolName: reader.GetString(1),
                Priority: reader.GetInt32(2),
                ConditionExpression: reader.GetString(3),
                Outcome: reader.GetString(4),
                ApproverRole: reader.GetString(5),
                PolicySummary: reader.GetString(6)
            ));
        }
        return rules;
    }

    public async Task<List<PolicyRuleRecord>> SearchPoliciesAsync(string? keyword = null)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(keyword))
        {
            cmd.CommandText = """
                SELECT RuleCode, TargetToolName, Priority, ConditionExpression,
                       Outcome, ApproverRole, PolicySummary
                FROM PolicyRules WHERE IsActive = 1 ORDER BY Priority ASC
                """;
        }
        else
        {
            cmd.CommandText = """
                SELECT RuleCode, TargetToolName, Priority, ConditionExpression,
                       Outcome, ApproverRole, PolicySummary
                FROM PolicyRules
                WHERE IsActive = 1
                  AND (RuleCode LIKE @q OR TargetToolName LIKE @q OR ConditionExpression LIKE @q OR PolicySummary LIKE @q)
                ORDER BY Priority ASC
                """;
            cmd.Parameters.AddWithValue("@q", $"%{keyword.Trim()}%");
        }

        var results = new List<PolicyRuleRecord>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new PolicyRuleRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6)
            ));
        }
        return results;
    }

    public async Task AddPolicyRuleAsync(PolicyRuleRecord rule)
    {
        await using var conn = new SqliteConnection(WriteConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO PolicyRules
            (RuleCode, TargetToolName, Priority, ConditionExpression, Outcome, ApproverRole, PolicySummary, IsActive)
            VALUES (@code, @tool, @prio, @expr, @outcome, @role, @summary, 1)
            """;
        cmd.Parameters.AddWithValue("@code", rule.RuleCode);
        cmd.Parameters.AddWithValue("@tool", rule.TargetToolName);
        cmd.Parameters.AddWithValue("@prio", rule.Priority);
        cmd.Parameters.AddWithValue("@expr", rule.ConditionExpression);
        cmd.Parameters.AddWithValue("@outcome", rule.Outcome);
        cmd.Parameters.AddWithValue("@role", rule.ApproverRole);
        cmd.Parameters.AddWithValue("@summary", rule.PolicySummary);
        await cmd.ExecuteNonQueryAsync();
    }
}

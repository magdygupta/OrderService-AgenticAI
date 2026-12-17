using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.SemanticKernel;
using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Database;

namespace OrderService.Api.AgenticAI.Plugins;

public sealed class AnalyticsSqlPlugin(
    InMemoryOrderDatabase database,
    PiiMaskingService maskingService,
    IHttpContextAccessor httpContextAccessor)
{
    private static readonly Regex ForbiddenKeywords = new(
        @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|REPLACE|TRUNCATE|ATTACH|DETACH|PRAGMA|VACUUM)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UnprivilegedStringFunctions = new(
        @"\b(SUBSTR|SUBSTRING|REPLACE|HEX|UNHEX|CHAR|UNICODE|PRINTF|UPPER|LOWER|TRIM|LTRIM|RTRIM|INSTR)\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [KernelFunction("list_analytics_tables")]
    [Description("Lists all exposed analytics database tables and their business descriptions. Call this first to discover which tables exist.")]
    public Task<string> ListAnalyticsTablesAsync()
        => database.ListTablesCatalogAsync();

    [KernelFunction("get_table_schemas")]
    [Description("Returns column definitions, data types, column comments, and foreign-key relationships for the requested table names.")]
    public Task<string> GetTableSchemasAsync(
        [Description("Array of table names discovered from list_analytics_tables.")] string[] tableNames)
        => database.GetTableSchemasAsync(tableNames);

    [KernelFunction("execute_readonly_sql")]
    [Description("Executes a single read-only SQLite SELECT or WITH query against exposed analytics tables and returns structured JSON rows.")]
    public async Task<string> ExecuteReadOnlySqlAsync(
        [Description("A single valid SQLite SELECT query using explicit JOINs.")] string sqlQuery)
    {
        var cleanedSql = sqlQuery.Trim().TrimEnd(';');
        var isPrivileged = maskingService.IsCurrentOperatorPrivileged();

        if (!cleanedSql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) &&
            !cleanedSql.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
        {
            return "SECURITY_ERROR: Only SELECT or WITH (CTE) queries are permitted.";
        }

        if (cleanedSql.Contains(';'))
        {
            return "SECURITY_ERROR: Multiple stacked SQL statements are blocked.";
        }

        if (ForbiddenKeywords.IsMatch(cleanedSql))
        {
            return "SECURITY_ERROR: Query contains forbidden write or administrative SQL keywords.";
        }

        if (!isPrivileged && UnprivilegedStringFunctions.IsMatch(cleanedSql))
        {
            return "SECURITY_ERROR: String-manipulation SQL functions are restricted for masked roles. Select columns directly.";
        }

        if (!Regex.IsMatch(cleanedSql, @"\bLIMIT\s+\d+\b", RegexOptions.IgnoreCase))
        {
            cleanedSql += " LIMIT 50";
        }

        try
        {
            await using var connection = await database.OpenAnalyticsReadOnlyConnectionAsync();

            await using var command = connection.CreateCommand();
            command.CommandText = cleanedSql;
            command.CommandTimeout = 5;

            await using var reader = await command.ExecuteReaderAsync();
            var authorizationResult = SQLitePCL.raw.sqlite3_set_authorizer(
                connection.Handle,
                (SQLitePCL.strdelegate_authorizer)null!,
                null);
            if (authorizationResult != SQLitePCL.raw.SQLITE_OK)
                throw new InvalidOperationException($"Failed to release analytics SQL authorizer (SQLite result: {authorizationResult}).");

            var rows = await maskingService.ReadAndMaskRowsAsync(reader);

            var user = httpContextAccessor.HttpContext?.User;
            await database.WriteAuditLogAsync(
                user?.FindFirstValue(ClaimTypes.Email) ?? "unknown",
                user?.FindFirstValue(ClaimTypes.Role) ?? "SupportAgent",
                "ANALYTICS_SQL_QUERY",
                "AnalyticsDB",
                isPrivileged ? "UNMASKED_READ" : "MASKED_READ",
                cleanedSql);

            var payload = JsonSerializer.Serialize(new
            {
                ExecutedSql = cleanedSql,
                PiiMaskingApplied = !isPrivileged,
                RowCount = rows.Count,
                Rows = rows
            });

            return $"<database_records>\n{payload}\n</database_records>";
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SQLitePCL.raw.SQLITE_AUTH)
        {
            return "SECURITY_ERROR: Query attempted to access a table outside the exposed analytics catalog.";
        }
        catch (InvalidOperationException ex)
        {
            return $"SECURITY_ERROR: Analytics query authorization could not be enforced. {ex.Message}";
        }
        catch (Exception ex)
        {
            return $"SQL_SYNTAX_ERROR: {ex.Message}. Inspect the table schemas and retry with corrected SQL.";
        }
    }
}
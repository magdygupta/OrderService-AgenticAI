using System.Text;
using Microsoft.Data.Sqlite;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task<SqliteConnection> OpenAnalyticsReadOnlyConnectionAsync()
    {
        var exposedTables = GetExposedAnalyticsTableNames();
        var connection = await OpenReadOnlyConnectionAsync();

        SQLitePCL.strdelegate_authorizer authorizer =
            (_, actionCode, tableName, _, databaseName, _) => actionCode switch
            {
                SQLitePCL.raw.SQLITE_SELECT or
                SQLitePCL.raw.SQLITE_FUNCTION or
                SQLitePCL.raw.SQLITE_RECURSIVE => SQLitePCL.raw.SQLITE_OK,
                SQLitePCL.raw.SQLITE_READ =>
                    string.Equals(databaseName, "main", StringComparison.OrdinalIgnoreCase) &&
                    tableName is not null && exposedTables.Contains(tableName)
                        ? SQLitePCL.raw.SQLITE_OK
                        : SQLitePCL.raw.SQLITE_DENY,
                _ => SQLitePCL.raw.SQLITE_DENY
            };

        var result = SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle, authorizer, null);
        if (result != SQLitePCL.raw.SQLITE_OK)
        {
            await connection.DisposeAsync();
            throw new InvalidOperationException($"Failed to restrict analytics SQL access (SQLite result: {result}).");
        }

        return connection;
    }

    public IReadOnlySet<string> GetExposedAnalyticsTableNames()
    {
        var exposedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = _keepAliveConnection.CreateCommand();
        cmd.CommandText = """
            SELECT name
            FROM sqlite_master
            WHERE type = 'table'
              AND name NOT LIKE 'sqlite_%'
              AND sql LIKE '%-- @expose:%'
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            exposedTables.Add(reader.GetString(0));

        return exposedTables;
    }

    public async Task<string> ListTablesCatalogAsync()
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT name, sql
            FROM sqlite_master
            WHERE type = 'table'
              AND name NOT LIKE 'sqlite_%'
              AND sql LIKE '%-- @expose:%'
            ORDER BY name
            """;

        var lines = new List<string>
        {
            "AVAILABLE ANALYTICS TABLES (call get_table_schemas with target table names to inspect columns, comments & foreign keys):"
        };

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var tableName = reader.GetString(0);
            var ddl = reader.GetString(1);
            lines.Add($"- {tableName}: {ExtractExposeDescription(ddl)}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    public async Task<string> GetTableSchemasAsync(IEnumerable<string> requestedTables)
    {
        var requestedSet = requestedTables
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (requestedSet.Count == 0)
            return "No table names were provided. Call list_analytics_tables first.";

        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT name, sql
            FROM sqlite_master
            WHERE type = 'table'
              AND name NOT LIKE 'sqlite_%'
              AND sql LIKE '%-- @expose:%'
            ORDER BY name
            """;

        var sb = new StringBuilder();
        var matchedCount = 0;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var tableName = reader.GetString(0);
            if (!requestedSet.Contains(tableName))
                continue;

            matchedCount++;
            sb.AppendLine($"-- Schema & Column Metadata for {tableName}:");
            sb.AppendLine(reader.GetString(1).Trim());
            sb.AppendLine();
        }

        return matchedCount == 0
            ? "No exposed analytics tables matched your request. Call list_analytics_tables first."
            : sb.ToString();
    }

    public IReadOnlyDictionary<string, string> GetPiiColumnCatalog()
    {
        var catalog = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        using var cmd = _keepAliveConnection.CreateCommand();
        cmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'table' AND sql LIKE '%-- @pii:%'";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var tableName = reader.GetString(0);
            var ddl = reader.GetString(1);

            foreach (var rawLine in ddl.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var piiIdx = rawLine.IndexOf("-- @pii:", StringComparison.OrdinalIgnoreCase);
                if (piiIdx < 0) continue;

                var colDef = rawLine[..piiIdx].Trim();
                var colName = colDef.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

                var tagPart = rawLine[(piiIdx + 8)..].Trim();
                var piiSpec = tagPart.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(colName) && !string.IsNullOrWhiteSpace(piiSpec))
                {
                    catalog[$"{tableName}.{colName}"] = piiSpec;
                }
            }
        }

        return catalog;
    }

    private static string ExtractExposeDescription(string ddl)
    {
        const string marker = "-- @expose:";
        var idx = ddl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return "Analytics table";

        var start = idx + marker.Length;
        var end = ddl.IndexOfAny(['\r', '\n'], start);
        return end > start ? ddl[start..end].Trim() : ddl[start..].Trim();
    }
}

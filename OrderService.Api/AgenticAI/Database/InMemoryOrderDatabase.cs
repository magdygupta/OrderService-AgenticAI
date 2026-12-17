using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase : IDisposable
{
    public const string WriteConnectionString = "Data Source=OrderAnalytics;Mode=Memory;Cache=Shared";
    public const string ReadOnlyConnectionString = "Data Source=OrderAnalytics;Mode=Memory;Cache=Shared";

    private readonly SqliteConnection _keepAliveConnection;
    private readonly PasswordHasher<string> _passwordHasher = new();

    public InMemoryOrderDatabase()
    {
        SQLitePCL.Batteries.Init();

        _keepAliveConnection = new SqliteConnection(WriteConnectionString);
        _keepAliveConnection.Open();
        InitializeSchemaAndSeedData();
    }

    public static async Task<SqliteConnection> OpenReadOnlyConnectionAsync()
    {
        var conn = new SqliteConnection(ReadOnlyConnectionString);
        await conn.OpenAsync();

        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA query_only = ON;";
        await pragma.ExecuteNonQueryAsync();

        return conn;
    }

    public void Dispose() => _keepAliveConnection.Dispose();
}
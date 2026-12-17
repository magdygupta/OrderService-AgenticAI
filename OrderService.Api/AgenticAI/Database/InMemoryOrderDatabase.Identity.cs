using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task<AuthenticatedUserRecord?> AuthenticateUserAsync(string email, string password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            return null;

        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT u.UserId, u.Email, u.FullName, u.PasswordHash,
                   COALESCE(r.Role, 'SupportAgent') AS Role,
                   COALESCE(r.DailyApprovalLimit, 100.0) AS DailyApprovalLimit
            FROM Users u
            LEFT JOIN UserRoles r ON LOWER(r.Email) = LOWER(u.Email) AND r.IsActive = 1
            WHERE LOWER(u.Email) = LOWER(@email) AND u.IsActive = 1
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@email", email.Trim());

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        var userId = reader.GetInt32(0);
        var dbEmail = reader.GetString(1);
        var fullName = reader.GetString(2);
        var storedHash = reader.GetString(3);
        var role = reader.GetString(4);
        var limit = Convert.ToDecimal(reader.GetDouble(5));

        var verifyResult = _passwordHasher.VerifyHashedPassword(dbEmail, storedHash, password);
        if (verifyResult == PasswordVerificationResult.Failed)
            return null;

        return new AuthenticatedUserRecord(userId, dbEmail, fullName, role, limit);
    }

    public async Task<UserRoleAssignment> GetUserRoleAssignmentAsync(string email)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Email, Role, DailyApprovalLimit
            FROM UserRoles
            WHERE LOWER(Email) = LOWER(@email) AND IsActive = 1
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@email", email.Trim());

        await using var reader = await cmd.ExecuteReaderAsync();
        if (await reader.ReadAsync())
        {
            return new UserRoleAssignment(
                Email: reader.GetString(0),
                Role: reader.GetString(1),
                DailyApprovalLimit: Convert.ToDecimal(reader.GetDouble(2))
            );
        }

        return new UserRoleAssignment(email.Trim(), "SupportAgent", 100.00m);
    }

    public async Task<List<UserRoleAssignment>> GetAllUserRolesAsync()
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Email, Role, DailyApprovalLimit FROM UserRoles WHERE IsActive = 1 ORDER BY Role, Email";

        var list = new List<UserRoleAssignment>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new UserRoleAssignment(
                reader.GetString(0),
                reader.GetString(1),
                Convert.ToDecimal(reader.GetDouble(2))
            ));
        }
        return list;
    }

    public async Task UpsertUserRoleAsync(UserRoleAssignment assignment)
    {
        await using var conn = new SqliteConnection(WriteConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO UserRoles (Email, Role, DailyApprovalLimit, IsActive)
            VALUES (@email, @role, @limit, 1)
            """;
        cmd.Parameters.AddWithValue("@email", assignment.Email.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@role", assignment.Role.Trim());
        cmd.Parameters.AddWithValue("@limit", (double)assignment.DailyApprovalLimit);
        await cmd.ExecuteNonQueryAsync();
    }
}

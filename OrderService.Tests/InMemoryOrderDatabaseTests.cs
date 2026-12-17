using OrderService.Api.AgenticAI.Database;
using Xunit;

namespace OrderService.Tests;

[Collection("SharedSqlite")]
public sealed class InMemoryOrderDatabaseTests : IDisposable
{
    private readonly InMemoryOrderDatabase _db = new();

    [Fact]
    public async Task AuthenticateUserAsync_ValidatesSeededAccountsAndRejectsWrongPassword()
    {
        var supervisor = await _db.AuthenticateUserAsync("supervisor@outlook.com", "Work@1234");
        Assert.NotNull(supervisor);
        Assert.Equal("Supervisor", supervisor.Role);

        var compliance = await _db.AuthenticateUserAsync("officer@gmail.com", "Work@1234");
        Assert.NotNull(compliance);
        Assert.Equal("ComplianceOfficer", compliance.Role);

        var invalid = await _db.AuthenticateUserAsync("supervisor@outlook.com", "WrongPass!");
        Assert.Null(invalid);
    }

    [Fact]
    public async Task ListTablesCatalogAsync_HidesInternalGovernanceTables()
    {
        var catalog = await _db.ListTablesCatalogAsync();

        Assert.Contains("Customers", catalog);
        Assert.Contains("Orders", catalog);
        Assert.DoesNotContain("Users", catalog);
        Assert.DoesNotContain("UserRoles", catalog);
        Assert.DoesNotContain("PolicyRules", catalog);
        Assert.DoesNotContain("AuditLogs", catalog);
    }

    [Fact]
    public async Task TryMarkOrderRefundedAsync_PreventsConcurrentDoubleRefund()
    {
        var firstAttempt = await _db.TryMarkOrderRefundedAsync("ORD-1003");
        var secondAttempt = await _db.TryMarkOrderRefundedAsync("ORD-1003");

        Assert.True(firstAttempt);
        Assert.False(secondAttempt);
    }

    public void Dispose() => _db.Dispose();
}
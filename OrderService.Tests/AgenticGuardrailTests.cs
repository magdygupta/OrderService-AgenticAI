using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using OrderService.Api.AgenticAI;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Plugins;
using Xunit;

namespace OrderService.Tests;

[Collection("SharedSqlite")]
public sealed class AgenticGuardrailTests : IDisposable
{
    private readonly InMemoryOrderDatabase _db = new();

    private (AnalyticsSqlPlugin SqlPlugin, OrderToolsPlugin OrderPlugin) CreatePluginsForRole(string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Email, $"{role.ToLowerInvariant()}@orderservice.local"),
            new Claim(ClaimTypes.Role, role)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:PiiHashKey"] = "test-key" })
            .Build();

        var masking = new PiiMaskingService(_db, accessor, config);
        return (
            new AnalyticsSqlPlugin(_db, masking, accessor),
            new OrderToolsPlugin(_db, masking, accessor)
        );
    }

    [Theory]
    [InlineData("DELETE FROM Orders")]
    [InlineData("SELECT * FROM Customers; DROP TABLE Orders")]
    [InlineData("UPDATE Orders SET Status = 'Refunded'")]
    public async Task ExecuteReadOnlySqlAsync_BlocksWriteAndStackedQueries(string maliciousSql)
    {
        var (sqlPlugin, _) = CreatePluginsForRole("ComplianceOfficer");
        var result = await sqlPlugin.ExecuteReadOnlySqlAsync(maliciousSql);

        Assert.StartsWith("SECURITY_ERROR:", result);
    }

    [Fact]
    public async Task ExecuteReadOnlySqlAsync_BlocksStringSlicingFunctionsForMaskedRoles()
    {
        var (supervisorSql, _) = CreatePluginsForRole("Supervisor");
        var blocked = await supervisorSql.ExecuteReadOnlySqlAsync("SELECT SUBSTR(Email, 1, 10) FROM Customers");
        Assert.Contains("SECURITY_ERROR:", blocked);

        var (complianceSql, _) = CreatePluginsForRole("ComplianceOfficer");
        var allowed = await complianceSql.ExecuteReadOnlySqlAsync("SELECT SUBSTR(Email, 1, 10) FROM Customers");
        Assert.Contains("<database_records>", allowed);
    }

    [Theory]
    [InlineData("SELECT Email, PasswordHash FROM Users")]
    [InlineData("SELECT PasswordHash FROM \"Users\"")]
    [InlineData("SELECT Role FROM main.UserRoles")]
    [InlineData("SELECT name FROM sqlite_master")]
    [InlineData("SELECT name FROM pragma_table_info('Users')")]
    [InlineData("WITH hidden_user AS (SELECT PasswordHash FROM Users) SELECT PasswordHash FROM hidden_user")]
    public async Task ExecuteReadOnlySqlAsync_BlocksReadsOutsideExposedTables(string sql)
    {
        var (sqlPlugin, _) = CreatePluginsForRole("Supervisor");
        var result = await sqlPlugin.ExecuteReadOnlySqlAsync(sql);

        Assert.StartsWith("SECURITY_ERROR:", result);
        Assert.Contains("outside the exposed analytics catalog", result);
    }

    [Fact]
    public async Task ExecuteReadOnlySqlAsync_AllowsCtesOverExposedTables()
    {
        var (sqlPlugin, _) = CreatePluginsForRole("Supervisor");
        var result = await sqlPlugin.ExecuteReadOnlySqlAsync(
            "WITH visible_orders AS (SELECT OrderId FROM Orders) SELECT OrderId FROM visible_orders");

        Assert.Contains("<database_records>", result);
        Assert.Contains("ORD-1001", result);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_WrapsOutputInXmlBoundaryAndMasksCustomerName()
    {
        var (_, orderPlugin) = CreatePluginsForRole("Supervisor");
        var output = await orderPlugin.GetOrderDetailsAsync("ORD-1002");

        Assert.StartsWith("<database_records>", output);
        Assert.EndsWith("</database_records>", output);
        Assert.Contains("P*** V***", output);
        Assert.DoesNotContain("Priya Verma", output);
    }

    public void Dispose() => _db.Dispose();
}
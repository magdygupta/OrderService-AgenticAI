using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using OrderService.Api.AgenticAI;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;
using Xunit;

namespace OrderService.Tests;

[Collection("SharedSqlite")]
public sealed class PiiMaskingServiceTests : IDisposable
{
    private readonly InMemoryOrderDatabase _db = new();

    private PiiMaskingService CreateServiceForRole(string role)
    {
        var claims = new[] { new Claim(ClaimTypes.Role, role) };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var httpContext = new DefaultHttpContext { User = principal };
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:PiiHashKey"] = "unit-test-secret-salt-2026"
            })
            .Build();

        return new PiiMaskingService(_db, accessor, config);
    }

    [Theory]
    [InlineData("priya.verma@example.com", "email", "p***@example.com")]
    [InlineData("Vidar Axel Oscar", "words", "V*** A*** O***")]
    [InlineData("+91-9822003344", "partial(0,4)", "**********3344")]
    [InlineData("KPO-MON-102", "partial(3,0)", "KPO********")]
    [InlineData("14 Jor Bagh, New Delhi", "redact(ADDRESS)", "[REDACTED ADDRESS]")]
    [InlineData("Anniversary gift", "redact(NOTE)", "[REDACTED NOTE]")]
    public void ApplyMask_Primitives_FormatAsExpected(string input, string spec, string expected)
    {
        var sut = CreateServiceForRole("Supervisor");
        var actual = sut.ApplyMask(input, spec);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ApplyMask_Hash_IsDeterministicAndStartsWithTok()
    {
        var sut = CreateServiceForRole("Supervisor");

        var first = sut.ApplyMask("Priya.Verma@Example.com", "hash");
        var second = sut.ApplyMask("priya.verma@example.com", "hash");

        Assert.StartsWith("TOK-", first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void MaskDto_MasksAnnotatedFieldsForSupervisor_AndUnmasksForComplianceOfficer()
    {
        var customer = new CustomerContext(2, "Priya Verma", "VIP", 0, false);

        var supervisorService = CreateServiceForRole("Supervisor");
        var masked = supervisorService.MaskDto(customer);
        Assert.Equal("P*** V***", masked!.FullName);

        var complianceService = CreateServiceForRole("ComplianceOfficer");
        var unmasked = complianceService.MaskDto(customer);
        Assert.Equal("Priya Verma", unmasked!.FullName);
    }

    [Fact]
    public async Task ReadAndMaskRowsAsync_MasksAliasedColumnsUsingBaseTableMetadata()
    {
        var sut = CreateServiceForRole("Supervisor");

        await using var conn = await InMemoryOrderDatabase.OpenReadOnlyConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Email AS ContactAddress, p.Name AS ItemTitle
            FROM Customers c, Products p
            WHERE c.CustomerId = 2 AND p.ProductId = 102
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = await sut.ReadAndMaskRowsAsync(reader);

        var row = Assert.Single(rows);
        Assert.Equal("p***@example.com", row["ContactAddress"]);
        Assert.Equal("4K OLED Studio Monitor", row["ItemTitle"]);
    }

    public void Dispose() => _db.Dispose();
}
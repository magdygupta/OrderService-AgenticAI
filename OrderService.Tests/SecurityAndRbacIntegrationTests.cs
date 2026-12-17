using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using OrderService.Api.AgenticAI.Models;
using OrderService.Api.AgenticAI.Security;
using Xunit;

namespace OrderService.Tests;

[Collection("SharedSqlite")]
public sealed class SecurityAndRbacIntegrationTests(TestWebApplicationFactory factory)
    : IClassFixture<TestWebApplicationFactory>
{
    private HttpClient CreateCookieClient()
        => factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    [Fact]
    public async Task UnauthenticatedApiRequest_Returns401Unauthorized()
    {
        var client = CreateCookieClient();
        var response = await client.GetAsync("/api/audit-logs");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Supervisor_CannotCreatePolicyRule_Returns403Forbidden()
    {
        var client = CreateCookieClient();
        var login = await client.PostAsJsonAsync("/auth/login-local",
            new LocalLoginRequest("supervisor@outlook.com", "Work@1234"));
        login.EnsureSuccessStatusCode();

        var newRule = new PolicyRuleRecord("POL-999", "execute_refund", 99, "Args.amount > 10", "RequireApproval", "Supervisor", "Test rule");
        var response = await client.PostAsJsonAsync("/api/policies", newRule);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ComplianceOfficer_CanCreatePolicyRule_Returns200Ok()
    {
        var client = CreateCookieClient();
        var login = await client.PostAsJsonAsync("/auth/login-local",
            new LocalLoginRequest("officer@gmail.com", "Work@1234"));
        login.EnsureSuccessStatusCode();

        var newRule = new PolicyRuleRecord("POL-998", "execute_refund", 98, "Args.amount > 4500", "RequireApproval", "ComplianceOfficer", "Audit threshold");
        var response = await client.PostAsJsonAsync("/api/policies", newRule);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ApproveEndpoint_EnforcesRequiredApproverRole_AndSingleUseKey()
    {
        const string approvalId = "APR-TEST01";
        HumanApprovalFilter.PendingApprovals[approvalId] = new PendingApprovalAction(
            ApprovalId: approvalId,
            FunctionName: "execute_refund",
            TargetEntityId: "ORD-1002",
            Amount: 300m,
            RequiredApproverRole: "Supervisor",
            Reason: "Fragile item > $250",
            RequestedAtUtc: DateTime.UtcNow
        );

        var complianceClient = CreateCookieClient();
        await complianceClient.PostAsJsonAsync("/auth/login-local",
            new LocalLoginRequest("officer@gmail.com", "Work@1234"));

        var forbiddenResp = await complianceClient.PostAsync($"/api/agent/approve/{approvalId}", null);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        var supervisorClient = CreateCookieClient();
        await supervisorClient.PostAsJsonAsync("/auth/login-local",
            new LocalLoginRequest("supervisor@outlook.com", "Work@1234"));

        var okResp = await supervisorClient.PostAsync($"/api/agent/approve/{approvalId}", null);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        const string executionKey = "ORD-1002:execute_refund:300.00";
        Assert.True(HumanApprovalFilter.ApprovedExecutions.TryRemove(executionKey, out _));
        Assert.False(HumanApprovalFilter.ApprovedExecutions.TryRemove(executionKey, out _));
    }
}

public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AI:Endpoint"] = "https://example.invalid/v1/",
                ["AI:ApiKey"] = "test-api-key",
                ["RAG:Url"] = "https://example.invalid",
                ["RAG:Key"] = "test-search-key"
            }));
    }
}

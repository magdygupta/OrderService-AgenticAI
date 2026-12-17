using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.Endpoints;

public static class AdministrationEndpoints
{
    public static IEndpointRouteBuilder MapAdministrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/audit-logs", async (InMemoryOrderDatabase db) =>
            Results.Ok(await db.GetRecentAuditLogsAsync(25)))
            .RequireAuthorization();

        endpoints.MapGet("/api/policies", async (InMemoryOrderDatabase db) =>
            Results.Ok(await db.SearchPoliciesAsync()))
            .RequireAuthorization();

        endpoints.MapPost("/api/policies", async (PolicyRuleRecord rule, InMemoryOrderDatabase db) =>
        {
            await db.AddPolicyRuleAsync(rule);
            return Results.Ok(new { Message = $"Rule {rule.RuleCode} saved to PolicyRules.", Rule = rule });
        }).RequireAuthorization("CanManagePolicies");

        endpoints.MapGet("/api/roles", async (InMemoryOrderDatabase db) =>
            Results.Ok(await db.GetAllUserRolesAsync()))
            .RequireAuthorization("CanManageRoles");

        endpoints.MapPost("/api/roles", async (UserRoleAssignment assignment, InMemoryOrderDatabase db) =>
        {
            await db.UpsertUserRoleAsync(assignment);
            return Results.Ok(new { Message = $"Assigned role '{assignment.Role}' to {assignment.Email}.", Assignment = assignment });
        }).RequireAuthorization("CanManageRoles");

        return endpoints;
    }
}

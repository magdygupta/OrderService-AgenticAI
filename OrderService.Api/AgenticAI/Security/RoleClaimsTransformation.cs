using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using OrderService.Api.AgenticAI.Database;

namespace OrderService.Api.AgenticAI.Security;

public sealed class RoleClaimsTransformation(InMemoryOrderDatabase database) : IClaimsTransformation
{
    public const string ApprovalLimitClaimType = "approval_limit";
    private const string TransformedMarkerClaim = "rbac_hydrated";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return principal;

        if (principal.HasClaim(c => c.Type == TransformedMarkerClaim))
            return principal;

        var email = principal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email))
            return principal;

        var assignment = await database.GetUserRoleAssignmentAsync(email);

        var identity = new ClaimsIdentity(
            principal.Claims.Where(c => c.Type != ClaimTypes.Role && c.Type != ApprovalLimitClaimType),
            principal.Identity.AuthenticationType,
            ClaimTypes.Name,
            ClaimTypes.Role);

        identity.AddClaim(new Claim(ClaimTypes.Role, assignment.Role));
        identity.AddClaim(new Claim(ApprovalLimitClaimType, assignment.DailyApprovalLimit.ToString(CultureInfo.InvariantCulture)));
        identity.AddClaim(new Claim(TransformedMarkerClaim, "true"));

        return new ClaimsPrincipal(identity);
    }
}
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;
using OrderService.Api.AgenticAI.Security;

namespace OrderService.Api.Endpoints;

public static class AuthenticationEndpoints
{
    public static IEndpointRouteBuilder MapAuthenticationEndpoints(
        this IEndpointRouteBuilder endpoints,
        bool isOAuthConfigured)
    {
        endpoints.MapPost("/auth/login-local", async (
            LocalLoginRequest request,
            InMemoryOrderDatabase db,
            HttpContext http) =>
        {
            var user = await db.AuthenticateUserAsync(request.Email, request.Password);
            if (user is null)
                return Results.Unauthorized();

            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, $"local-{user.UserId}"),
                new Claim(ClaimTypes.Name, user.FullName),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role),
                new Claim(RoleClaimsTransformation.ApprovalLimitClaimType, user.DailyApprovalLimit.ToString("F2"))
            };

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

            return Results.Ok(new
            {
                Authenticated = true,
                Name = user.FullName,
                Email = user.Email,
                Role = user.Role,
                DailyApprovalLimit = user.DailyApprovalLimit
            });
        });

        endpoints.MapGet("/auth/login", () =>
        {
            if (!isOAuthConfigured)
                return Results.BadRequest(new { Message = "OAuth:ClientId and OAuth:ClientSecret are not configured yet." });

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = "/" },
                ["GoogleOAuth"]
            );
        });

        endpoints.MapGet("/auth/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true)
                return Results.Ok(new { Authenticated = false, OAuthConfigured = isOAuthConfigured });

            return Results.Ok(new
            {
                Authenticated = true,
                OAuthConfigured = isOAuthConfigured,
                Name = user.FindFirstValue(ClaimTypes.Name) ?? "Authenticated User",
                Email = user.FindFirstValue(ClaimTypes.Email) ?? "",
                Role = user.FindFirstValue(ClaimTypes.Role) ?? "SupportAgent",
                DailyApprovalLimit = user.FindFirstValue(RoleClaimsTransformation.ApprovalLimitClaimType) ?? "100.00",
                Picture = user.FindFirstValue("picture") ?? ""
            });
        });

        endpoints.MapPost("/auth/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { Authenticated = false });
        });

        return endpoints;
    }
}

using System.ClientModel;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Azure;
using Azure.Search.Documents.Indexes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.AI;
using Microsoft.SemanticKernel.ChatCompletion;
using OpenAI;
using OrderService.Api.AgenticAI;
using OrderService.Api.AgenticAI.Database;
using OrderService.Api.AgenticAI.Models;
using OrderService.Api.AgenticAI.Orchestration;
using OrderService.Api.AgenticAI.Security;
using OrderService.Api.AgenticAI.Services;
using OrderService.Api.Endpoints;
using OrderService.Api.RAGAI.Models;
using OrderService.Api.RAGAI.Plugins;
using OrderService.Api.RAGAI.Services;


var builder = WebApplication.CreateBuilder(args);

var oauthClientId = builder.Configuration["OAuth:ClientId"];
var oauthClientSecret = builder.Configuration["OAuth:ClientSecret"];
var isOAuthConfigured = !string.IsNullOrWhiteSpace(oauthClientId) && !string.IsNullOrWhiteSpace(oauthClientSecret);

var authBuilder = builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = isOAuthConfigured ? "GoogleOAuth" : CookieAuthenticationDefaults.AuthenticationScheme;
})
.AddCookie(options =>
{
    options.Cookie.Name = "OrderAgent.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        ctx.Response.Redirect("/");
        return Task.CompletedTask;
    };
});

if (isOAuthConfigured)
{
    authBuilder.AddOAuth("GoogleOAuth", options =>
    {
        options.ClientId = oauthClientId!;
        options.ClientSecret = oauthClientSecret!;
        options.CallbackPath = "/signin-google";
        options.AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        options.TokenEndpoint = "https://oauth2.googleapis.com/token";
        options.UserInformationEndpoint = "https://www.googleapis.com/oauth2/v3/userinfo";
        options.SaveTokens = true;

        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");

        options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "sub");
        options.ClaimActions.MapJsonKey(ClaimTypes.Name, "name");
        options.ClaimActions.MapJsonKey(ClaimTypes.Email, "email");
        options.ClaimActions.MapJsonKey("picture", "picture");

        options.Events = new OAuthEvents
        {
            OnCreatingTicket = async context =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);

                using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
                response.EnsureSuccessStatusCode();

                using var user = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                context.RunClaimActions(user.RootElement);
            }
        };
    });
}

builder.Services.AddTransient<IClaimsTransformation, RoleClaimsTransformation>();

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CanManagePolicies", policy =>
        policy.RequireRole("ComplianceOfficer", "Admin"));

    options.AddPolicy("CanManageRoles", policy =>
        policy.RequireRole("Admin"));
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<InMemoryOrderDatabase>();
builder.Services.AddSingleton<PiiMaskingService>();

// =========================================================================
// RAG: GEMINI EMBEDDINGS & AZURE AI SEARCH VECTOR STORE
// =========================================================================
var aiEndpoint = builder.Configuration["AI:Endpoint"]
    ?? throw new InvalidOperationException("AI:Endpoint is missing.");
var aiApiKey = builder.Configuration["AI:ApiKey"]
    ?? throw new InvalidOperationException("AI:ApiKey is missing.");

var openAiClient = new OpenAIClient(
    new ApiKeyCredential(aiApiKey),
    new OpenAIClientOptions { Endpoint = new Uri(aiEndpoint) });

IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator = openAiClient
    .GetEmbeddingClient("gemini-embedding-001")
    .AsIEmbeddingGenerator(defaultModelDimensions: 768);

builder.Services.AddSingleton(embeddingGenerator);

var ragUrl = builder.Configuration["RAG:Url"]
    ?? throw new InvalidOperationException("RAG:Url is missing.");
var ragKey = builder.Configuration["RAG:Key"]
    ?? throw new InvalidOperationException("RAG:Key is missing.");

builder.Services.AddSingleton(
    new SearchIndexClient(new Uri(ragUrl), new AzureKeyCredential(ragKey)));

builder.Services.AddAzureAISearchVectorStore();
builder.Services.AddAzureAISearchCollection<TenantDocumentChunk>("tenant-documents");

builder.Services.AddSingleton<IPolicyContextProvider, OrderContextProvider>();
builder.Services.AddSingleton<IPolicyContextProvider, SupplierContextProvider>();

builder.Services.AddSingleton<HumanApprovalFilter>();
builder.Services.AddSingleton<TenantDocumentIngestionService>();
builder.Services.AddSingleton<TenantRagPlugin>();
builder.Services.AddSingleton<TenantDocumentIngestionService>();

builder.Services.AddSingleton<MultiAgentOrchestrator>();

var app = builder.Build();

app.Services.GetRequiredService<InMemoryOrderDatabase>();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

var sessions = new ConcurrentDictionary<string, ChatHistory>();
app.MapSystemEndpoints();
app.MapAuthenticationEndpoints(isOAuthConfigured);
app.MapAgentEndpoints(sessions);
app.MapRagEndpoints();
app.MapAdministrationEndpoints();

app.Run();

using AgenticAi.Application.Prompts;
using AgenticAi.Identity;
using AgenticAi.Infrastructure.BusinessData;
using AgenticAi.Infrastructure.Prompts;
using AgenticAi.McpServer;
using AgenticAi.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

var builder = WebApplication.CreateBuilder(args);

builder.AddKeyVaultSecretsIfConfigured();
builder.AddServiceDefaults();

// With Entra ID, Data API builder requires the MCP server's own token and the role it reads the views as. In
// development it stays as in stage 4, reachable only from this computer. See decision 21.
var auth = AuthSettings.Read(builder);
builder.Services.AddBusinessData(http =>
{
    if (auth.Mode is AuthMode.Entra)
    {
        http.AddServiceToken(Roles.DataRead).ConfigureHttpClient(client => client.DefaultRequestHeaders.Add("X-MS-API-ROLE", Roles.DataRead));
    }
});
builder.Services.AddSingleton<IToolDescriptions>(ToolDescriptionProvider.Load());
builder.Services.AddDataTools();
builder.Services.AddMcpServer().WithHttpTransport();

// Only the API may call the tools: a token for this server's audience, with the Tools.Call role. A request without
// one gets 401 with the protected resource metadata, as the MCP specification asks.
builder.AddTokenValidation().AddMcp(options => options.ResourceMetadata = new ProtectedResourceMetadata
{
    ResourceName = "Agentic AI data tools",
    AuthorizationServers = auth.Mode is AuthMode.Entra ? [auth.Authority] : [],
});
builder.Services.Configure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
});
builder.Services.AddAuthorizationBuilder().AddPolicy(Roles.ToolsCall, policy => policy.RequireRole(Roles.ToolsCall));

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.MapDefaultEndpoints();
app.MapMcp("/mcp").RequireAuthorization(Roles.ToolsCall);

app.Run();

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AgenticAi.ApiService;
using AgenticAi.Application.Memory;
using AgenticAi.Identity;
using AgenticAi.Infrastructure.Audit;
using AgenticAi.Infrastructure.BusinessData;
using AgenticAi.Infrastructure.Knowledge;
using AgenticAi.Infrastructure.Memory;
using AgenticAi.Infrastructure.Models;
using AgenticAi.Infrastructure.Safety;
using AgenticAi.ServiceDefaults;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Secrets come from Key Vault only when it is configured. Locally they come from user-secrets, through the AppHost.
builder.AddKeyVaultSecretsIfConfigured();
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddModels();
builder.Services.AddKnowledgeSearch();
builder.Services.AddDataToolsClient(http => http.AddServiceToken(Roles.ToolsCall));
builder.Services.AddMemory();
builder.Services.AddAuditLog();
builder.Services.AddContentSafety();
builder.Services.AddHostedService<GuardWarmUp>();

// Cosmos DB holds the conversation memory, the run checkpoints and the daily token counts. Locally the emulator; in
// Azure, Entra ID.
if (builder.Configuration.GetValue<MemoryStore?>("Memory:Store") is null or MemoryStore.Cosmos)
{
    builder.AddAzureCosmosClient("cosmos", configureClientOptions: (_, options) =>
        options.UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

// Every chat endpoint needs a token for this API with one of the two chat roles. See decision 21.
builder.AddTokenValidation();
var allowApplicationCallers = builder.Configuration.GetValue<bool>("Auth:AllowApplicationCallers");
builder.Services.AddAuthorizationBuilder().AddPolicy(ChatUsers.Policy, policy => policy
    .RequireAuthenticatedUser()
    .RequireAssertion(context => ChatUsers.From(context.User, allowApplicationCallers) is not null));

builder.Services.AddOptions<UsageLimits>().BindConfiguration(UsageLimits.Section).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Counted in the store every instance shares: Cosmos DB in Azure, memory locally. See decision 26.
    options.AddPolicy(UsageLimits.Policy, context =>
    {
        var services = context.RequestServices;
        var limit = services.GetRequiredService<IOptions<UsageLimits>>().Value.QuestionsPerMinute;
        return RateLimitPartition.Get(ChatUsers.PartitionOf(context.User), user => new SharedMinuteLimiter(
            services.GetRequiredService<IRequestCounter>(), user, limit, services.GetRequiredService<TimeProvider>()));
    });
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return new ValueTask(TypedResults
            .Problem("Too many questions this minute. Try again shortly.", statusCode: StatusCodes.Status429TooManyRequests)
            .ExecuteAsync(context.HttpContext));
    };
});

// Reject anything that isn't a valid request, including a "system" speaker, with a 400 response.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.RespectNullableAnnotations = true;
    options.SerializerOptions.RespectRequiredConstructorParameters = true;
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapDefaultEndpoints();
app.MapChat();
app.MapAccount();

app.Run();

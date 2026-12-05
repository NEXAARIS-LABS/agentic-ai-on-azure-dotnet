using System.Text.Json;
using System.Text.Json.Serialization;
using AgenticAi.ApiService;
using AgenticAi.Infrastructure.BusinessData;
using AgenticAi.Infrastructure.Knowledge;
using AgenticAi.Infrastructure.Memory;
using AgenticAi.Infrastructure.Models;
using AgenticAi.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddModels();
builder.Services.AddKnowledgeSearch();
builder.Services.AddDataToolsClient();
builder.Services.AddMemory();

// Cosmos DB holds the conversation memory and the run checkpoints. Locally the emulator; in Azure, Entra ID.
if (builder.Configuration.GetValue<MemoryStore?>("Memory:Store") is null or MemoryStore.Cosmos)
{
    builder.AddAzureCosmosClient("cosmos", configureClientOptions: (_, options) =>
        options.UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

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
app.MapDefaultEndpoints();
app.MapChat();

app.Run();

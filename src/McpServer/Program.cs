using AgenticAi.Application.Prompts;
using AgenticAi.Infrastructure.BusinessData;
using AgenticAi.Infrastructure.Prompts;
using AgenticAi.McpServer;
using AgenticAi.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddBusinessData();
builder.Services.AddSingleton<IToolDescriptions>(ToolDescriptionProvider.Load());
builder.Services.AddDataTools();
builder.Services.AddMcpServer().WithHttpTransport();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapMcp("/mcp");

app.Run();

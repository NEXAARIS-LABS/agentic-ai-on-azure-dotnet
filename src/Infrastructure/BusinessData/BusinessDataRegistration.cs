using AgenticAi.Application.BusinessData;
using AgenticAi.Application.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgenticAi.Infrastructure.BusinessData;

public static class BusinessDataRegistration
{
    /// <summary>Reads the business data through Data API builder, found by service discovery as "dab".</summary>
    public static IServiceCollection AddBusinessData(this IServiceCollection services)
    {
        services.AddHttpClient<IBusinessData, DataApiBuilderClient>(http =>
        {
            http.BaseAddress = new Uri("http://dab/");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        return services.AddSingleton<BusinessDataUseCase>();
    }

    /// <summary>Connects to the MCP server for the data tools. The chat works without them.</summary>
    public static IServiceCollection AddDataToolsClient(this IServiceCollection services)
    {
        // No retries: a tool call is part of a model reply, and the model is told if it fails.
        services.AddHttpClient(McpDataTools.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(30));
        services.TryAddSingleton(TimeProvider.System);
        return services.AddSingleton<IDataTools, McpDataTools>();
    }
}

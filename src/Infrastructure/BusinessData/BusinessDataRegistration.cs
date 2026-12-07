using AgenticAi.Application.BusinessData;
using AgenticAi.Application.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgenticAi.Infrastructure.BusinessData;

public static class BusinessDataRegistration
{
    /// <summary>Reads the business data through Data API builder, found by service discovery as "dab".</summary>
    /// <param name="configureHttp">Adds to the HTTP client, such as the MCP server's token for Data API builder.</param>
    public static IServiceCollection AddBusinessData(this IServiceCollection services, Action<IHttpClientBuilder>? configureHttp = null)
    {
        var http = services.AddHttpClient<IBusinessData, DataApiBuilderClient>(client =>
        {
            client.BaseAddress = new Uri("http://dab/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        configureHttp?.Invoke(http);
        return services.AddSingleton<BusinessDataUseCase>();
    }

    /// <summary>Connects to the MCP server for the data tools. The chat works without them.</summary>
    /// <param name="configureHttp">Adds to the HTTP client, such as the API's token for the MCP server.</param>
    public static IServiceCollection AddDataToolsClient(this IServiceCollection services, Action<IHttpClientBuilder>? configureHttp = null)
    {
        // No retries: a tool call is part of a model reply, and the model is told if it fails.
        var http = services.AddHttpClient(McpDataTools.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        configureHttp?.Invoke(http);
        services.TryAddSingleton(TimeProvider.System);
        return services.AddSingleton<IDataTools, McpDataTools>();
    }
}

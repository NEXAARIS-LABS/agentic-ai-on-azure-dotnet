using System.ClientModel.Primitives;
using AgenticAi.Application;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OpenAI;

namespace AgenticAi.Infrastructure.Models;

public static class ModelRegistration
{
    /// <summary>Registers the configured model provider. Invalid settings stop the app at start-up.</summary>
    public static IServiceCollection AddModels(this IServiceCollection services)
    {
        services.AddOptions<ModelOptions>()
            .BindConfiguration(ModelOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ModelProviderOptions>()
            .BindConfiguration(ModelProviderOptions.Section)
            .ValidateDataAnnotations()
            .Validate(
                options => options.Endpoint is { IsAbsoluteUri: true, Scheme: "http" or "https" },
                "ModelProvider:Endpoint must be a full http or https address.")
            .ValidateOnStart();

        // Telemetry is outermost, so retries count as one model call.
        services.AddChatClient(CreateClient)
            .UseOpenTelemetry(sourceName: "AgenticAi.Models")
            .Use((inner, provider) => new ResilientChatClient(
                inner,
                provider.GetRequiredService<IOptions<ModelProviderOptions>>().Value.ResponseTimeout,
                retryDelay: TimeSpan.FromSeconds(1)));

        return services.AddSingleton<ChatUseCase>();
    }

    private static IChatClient CreateClient(IServiceProvider services)
    {
        var provider = services.GetRequiredService<IOptions<ModelProviderOptions>>().Value;
        var model = services.GetRequiredService<IOptions<ModelOptions>>().Value.Name;

        return provider.Provider switch
        {
            ModelProvider.Foundry => CreateFoundryClient(provider, model),
            _ => CreateOllamaClient(provider, model),
        };
    }

    // ResilientChatClient handles timeouts, so the HTTP client must not have its own.
    private static OllamaApiClient CreateOllamaClient(ModelProviderOptions provider, string model) =>
        new(new HttpClient { BaseAddress = provider.Endpoint, Timeout = Timeout.InfiniteTimeSpan }, model);

    private static IChatClient CreateFoundryClient(ModelProviderOptions provider, string deployment)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = provider.Endpoint,
            NetworkTimeout = Timeout.InfiniteTimeSpan,
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };

        // Microsoft's documented way to sign in with Entra ID. The constructor is still marked experimental.
#pragma warning disable OPENAI001
        var authentication = new BearerTokenPolicy(new DefaultAzureCredential(), "https://ai.azure.com/.default");
        return new OpenAI.Chat.ChatClient(deployment, authentication, options).AsIChatClient();
#pragma warning restore OPENAI001
    }
}

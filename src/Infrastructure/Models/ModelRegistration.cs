using System.ClientModel.Primitives;
using AgenticAi.Application;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Infrastructure.Knowledge;
using AgenticAi.Infrastructure.Prompts;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using OpenAI;

namespace AgenticAi.Infrastructure.Models;

public static class ModelRegistration
{
    /// <summary>The key of the model client without function calling, which the agents use.</summary>
    public const string AgentClientKey = "agents";

    /// <summary>Registers the configured model provider and the prompts. Invalid settings or prompts stop the app at start-up.</summary>
    public static IServiceCollection AddModels(this IServiceCollection services)
    {
        services.AddOptions<ModelOptions>()
            .BindConfiguration(ModelOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddProvider();

        // The model without function calling. The single agent and each agent with tools add their own, with their own limit.
        // Telemetry comes first, so retries count as one model call.
        services.AddKeyedChatClient(AgentClientKey, CreateClient)
            // Set explicitly, because an environment variable can otherwise add message content to the trace.
            .UseOpenTelemetry(sourceName: "AgenticAi.Models", configure: telemetry => telemetry.EnableSensitiveData = false)
            .Use(inner => new PromptTelemetryChatClient(inner))
            .Use((inner, provider) => new ResilientChatClient(
                inner,
                provider.GetRequiredService<IOptions<ModelProviderOptions>>().Value.ResponseTimeout,
                retryDelay: TimeSpan.FromSeconds(1)));

        // For the quote check and the summary. The single agent and the agents add function calling of their own.
        services.AddChatClient(provider => provider.GetRequiredKeyedService<IChatClient>(AgentClientKey))
            .Use((inner, provider) => new FunctionInvokingChatClient(inner, provider.GetService<ILoggerFactory>(), provider)
            {
                MaximumIterationsPerRequest = provider.GetRequiredService<IOptions<ModelOptions>>().Value.MaxToolRounds,
            });

        services.AddOptions<ChatModeOptions>().BindConfiguration(ChatModeOptions.Section).ValidateOnStart();
        services.AddOptions<AgentOptions>().BindConfiguration(AgentOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<AgentChatUseCase>(
            provider, provider.GetRequiredKeyedService<IChatClient>(AgentClientKey)));

        services.AddSingleton<IPromptProvider>(PromptProvider.Load());
        services.AddSingleton<IToolDescriptions>(ToolDescriptionProvider.Load());
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<ChatUseCase>(
            provider, provider.GetRequiredKeyedService<IChatClient>(AgentClientKey)));
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<VerifiedChatUseCase>(
            provider, provider.GetRequiredKeyedService<IChatClient>(AgentClientKey)));
        return services.AddSingleton<CitationUseCase>().AddSingleton<SummaryUseCase>();
    }

    /// <summary>Registers the configured embedding model.</summary>
    internal static IServiceCollection AddEmbeddings(this IServiceCollection services)
    {
        services.AddProvider();
        services.AddOptions<EmbeddingOptions>()
            .BindConfiguration(EmbeddingOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddEmbeddingGenerator(CreateEmbeddingGenerator)
            .UseOpenTelemetry(sourceName: "AgenticAi.Models", configure: telemetry => telemetry.EnableSensitiveData = false);

        return services.AddSingleton<Embedder>();
    }

    private static void AddProvider(this IServiceCollection services) =>
        services.AddOptions<ModelProviderOptions>()
            .BindConfiguration(ModelProviderOptions.Section)
            .ValidateDataAnnotations()
            .Validate(
                options => options.Endpoint is { IsAbsoluteUri: true, Scheme: "http" or "https" },
                "ModelProvider:Endpoint must be a full http or https address.")
            .ValidateOnStart();

    private static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(IServiceProvider services)
    {
        var provider = services.GetRequiredService<IOptions<ModelProviderOptions>>().Value;
        var model = services.GetRequiredService<IOptions<EmbeddingOptions>>().Value.Model;

        return provider.Provider switch
        {
            ModelProvider.Foundry => CreateFoundryEmbeddingGenerator(provider, model),
            _ => new OllamaApiClient(provider.Endpoint!, model),
        };
    }

    private static IChatClient CreateClient(IServiceProvider services)
    {
        var provider = services.GetRequiredService<IOptions<ModelProviderOptions>>().Value;
        var model = services.GetRequiredService<IOptions<ModelOptions>>().Value;

        return provider.Provider switch
        {
            ModelProvider.Foundry => CreateFoundryClient(provider, model),
            _ => CreateOllamaClient(provider, model.Name),
        };
    }

    // ResilientChatClient handles timeouts, so the HTTP client must not have its own.
    private static IChatClient CreateOllamaClient(ModelProviderOptions provider, string model) =>
        new ChatClientBuilder(
            new OllamaApiClient(
                new HttpClient(new OllamaToolNameHandler { InnerHandler = new HttpClientHandler() })
                {
                    BaseAddress = provider.Endpoint,
                    Timeout = Timeout.InfiniteTimeSpan,
                },
                model))
            .ConfigureOptions(options => options
                .AddOllamaOption(OllamaOption.NumCtx, provider.ContextLength)
                // Reasoning delays the first word, and the local models do as well without it. See ADR 12.
                .AddOllamaOption(OllamaOption.Think, false))
            .Build();

    private static IChatClient CreateFoundryClient(ModelProviderOptions provider, ModelOptions model)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = provider.Endpoint,
            NetworkTimeout = Timeout.InfiniteTimeSpan,
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };

        // Microsoft's documented way to sign in with Entra ID. The constructor is still marked experimental.
#pragma warning disable OPENAI001
        var client = new OpenAI.Chat.ChatClient(model.Name, SignIn(), options).AsIChatClient();
#pragma warning restore OPENAI001
        return new ChatClientBuilder(client).ConfigureOptions(options => WithReasoning(options, model.ReasoningEffort)).Build();
    }

    /// <summary>Asks for the configured reasoning effort, unless the request already chose one.</summary>
    internal static void WithReasoning(ChatOptions options, ReasoningEffort? effort)
    {
        if (effort is not null && options.Reasoning?.Effort is null)
        {
            // A new object, so that options the caller holds are left as they were.
            options.Reasoning = new ReasoningOptions { Effort = effort, Output = options.Reasoning?.Output };
        }
    }

    private static IEmbeddingGenerator<string, Embedding<float>> CreateFoundryEmbeddingGenerator(
        ModelProviderOptions provider, string deployment)
    {
#pragma warning disable OPENAI001
        return new OpenAI.Embeddings.EmbeddingClient(
            deployment, SignIn(), new OpenAIClientOptions { Endpoint = provider.Endpoint })
            .AsIEmbeddingGenerator(ChunkRecord.Dimensions);
#pragma warning restore OPENAI001
    }

    private static BearerTokenPolicy SignIn() => new(new DefaultAzureCredential(), "https://ai.azure.com/.default");
}

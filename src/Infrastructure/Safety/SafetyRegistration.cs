using AgenticAi.Application;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using AgenticAi.Infrastructure.Models;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Safety;

public static class SafetyRegistration
{
    /// <summary>
    /// Registers the configured guard: off; the prompt-injection classifier, with the chat model's own checks after it
    /// for the targets configured; or Azure AI Content Safety. See decision 22.
    /// </summary>
    public static IServiceCollection AddContentSafety(this IServiceCollection services)
    {
        services.AddOptions<ContentSafetyOptions>()
            .BindConfiguration(ContentSafetyOptions.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IValidateOptions<ContentSafetyOptions>, ClassifierFiles>();

        // No retries, as for every client here: a check that fails blocks instead.
        services.AddHttpClient(nameof(AzureContentSafetyGuard));

        return services.AddSingleton<IContentGuard>(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<ContentSafetyOptions>>().Value;
            return settings.Provider switch
            {
                ContentSafetyProvider.Local => Local(provider, settings),
                ContentSafetyProvider.Azure => new AzureContentSafetyGuard(
                    provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AzureContentSafetyGuard)),
                    Credential(settings),
                    provider.GetRequiredService<IOptions<ContentSafetyOptions>>()),
                _ => NoGuard.Instance,
            };
        });
    }

    private static IContentGuard Local(IServiceProvider provider, ContentSafetyOptions settings)
    {
        var classifier = new PromptInjectionClassifier(
            Path.Combine(settings.Classifier.Directory!, settings.Classifier.ModelPath),
            ClassifierTokenizer.Load(Path.Combine(settings.Classifier.Directory!, settings.Classifier.TokenizerPath)),
            settings.Classifier.Threshold,
            settings.Classifier.ThreadsToUse,
            settings.Classifier.ChecksToUse,
            settings.Classifier.RetrievedThreshold);
        if (settings.ChatModelChecks.Count == 0)
        {
            return classifier;
        }

        var criteria = new ChatModelGuard(
            provider.GetRequiredKeyedService<IChatClient>(ModelRegistration.AgentClientKey),
            provider.GetRequiredService<IPromptProvider>(),
            provider.GetRequiredService<IOptions<ModelOptions>>().Value,
            settings.ChatModelChecks.ToHashSet());
        return new LayeredGuard([classifier, criteria]);
    }

    private static TokenCredential Credential(ContentSafetyOptions settings) =>
        settings.ManagedIdentityClientId is { Length: > 0 } clientId
            ? new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId))
            : new DefaultAzureCredential();
}

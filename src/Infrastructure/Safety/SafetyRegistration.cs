using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using AgenticAi.Infrastructure.Models;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Safety;

public static class SafetyRegistration
{
    /// <summary>Registers the configured guard: off, Granite Guardian in Ollama, or Azure AI Content Safety.</summary>
    public static IServiceCollection AddContentSafety(this IServiceCollection services)
    {
        services.AddOptions<ContentSafetyOptions>()
            .BindConfiguration(ContentSafetyOptions.Section).ValidateDataAnnotations().ValidateOnStart();

        // No retries, as for every client here: a check that fails blocks instead.
        services.AddHttpClient<GraniteGuardian>((provider, http) =>
            http.BaseAddress = provider.GetRequiredService<IOptions<ModelProviderOptions>>().Value.Endpoint);
        services.AddHttpClient(nameof(AzureContentSafetyGuard));

        return services.AddSingleton<IContentGuard>(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<ContentSafetyOptions>>().Value;
            return settings.Provider switch
            {
                ContentSafetyProvider.Local => provider.GetRequiredService<GraniteGuardian>(),
                ContentSafetyProvider.Azure => new AzureContentSafetyGuard(
                    provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AzureContentSafetyGuard)),
                    Credential(settings),
                    provider.GetRequiredService<IOptions<ContentSafetyOptions>>()),
                _ => NoGuard.Instance,
            };
        });
    }

    private static TokenCredential Credential(ContentSafetyOptions settings) =>
        settings.ManagedIdentityClientId is { Length: > 0 } clientId
            ? new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId))
            : new DefaultAzureCredential();
}

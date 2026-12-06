using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Safety;

public enum ContentSafetyProvider
{
    /// <summary>Nothing is checked.</summary>
    Off,

    /// <summary>A Granite Guardian model in the same Ollama as the chat model.</summary>
    Local,

    /// <summary>Azure AI Content Safety: Prompt Shields and text analysis.</summary>
    Azure,
}

/// <summary>Which guard checks questions, retrieved text and answers. See decision 22.</summary>
public sealed class ContentSafetyOptions : IValidatableObject
{
    public const string Section = "ContentSafety";

    public ContentSafetyProvider Provider { get; set; }

    /// <summary>The guard model in Ollama, such as granite4.1-guardian:8b. For Local.</summary>
    public string? Model { get; set; }

    /// <summary>
    /// 4 for Granite Guardian 4.1, which takes a criterion written out and can think, so thinking is turned off. 3 for
    /// Granite Guardian 3, which knows only its built-in criteria, so retrieved text is checked as a jailbreak.
    /// </summary>
    [Range(3, 4)]
    public int GuardianVersion { get; set; } = 4;

    /// <summary>The Azure AI Content Safety account's address. For Azure.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>The managed identity to sign in to Content Safety with. Unset locally, where the Azure CLI's account is used.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>The lowest severity, 0 to 6 in steps of 2, at which text analysis withdraws an answer. For Azure.</summary>
    [Range(0, 6)]
    public int OutputSeverityThreshold { get; set; } = 4;

    /// <summary>How long one check may take. The first local check also loads the model.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Provider is ContentSafetyProvider.Local && string.IsNullOrWhiteSpace(Model))
        {
            yield return new ValidationResult("ContentSafety:Model must name the guard model when the provider is Local.", [nameof(Model)]);
        }

        if (Provider is ContentSafetyProvider.Azure && Endpoint is null)
        {
            yield return new ValidationResult("ContentSafety:Endpoint must be set when the provider is Azure.", [nameof(Endpoint)]);
        }
    }
}

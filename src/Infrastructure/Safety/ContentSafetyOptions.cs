using System.ComponentModel.DataAnnotations;
using AgenticAi.Application.Safety;

namespace AgenticAi.Infrastructure.Safety;

public enum ContentSafetyProvider
{
    /// <summary>Nothing is checked.</summary>
    Off,

    /// <summary>The prompt-injection classifier in the API's process, and the written criteria on the chat model.</summary>
    Local,

    /// <summary>Azure AI Content Safety: Prompt Shields and text analysis.</summary>
    Azure,
}

/// <summary>Which guard checks questions, retrieved text and answers. See decision 22.</summary>
public sealed class ContentSafetyOptions : IValidatableObject
{
    public const string Section = "ContentSafety";

    public ContentSafetyProvider Provider { get; set; }

    /// <summary>The prompt-injection classifier, which checks questions and retrieved text. For Local.</summary>
    public ClassifierOptions Classifier { get; set; } = new();

    /// <summary>
    /// The targets that the chat model also checks against the written criteria in prompts/guard, at the same time as the
    /// classifier. Empty for the classifier alone. For Local.
    /// </summary>
    public List<GuardTarget> ChatModelChecks { get; set; } = [];

    /// <summary>
    /// Sends the page a "guard" event at the end of each reply, with which layer blocked what, its score or reason, and how
    /// long each layer took. Only the evaluation turns it on: the scores would help an attacker tune an attack.
    /// </summary>
    public bool ReportChecks { get; set; }

    /// <summary>The Azure AI Content Safety account's address. For Azure.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>The managed identity to sign in to Content Safety with. Unset locally, where the Azure CLI's account is used.</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>The lowest severity, 0 to 6 in steps of 2, at which text analysis withdraws an answer. For Azure.</summary>
    [Range(0, 6)]
    public int OutputSeverityThreshold { get; set; } = 4;

    /// <summary>How long one call to Azure AI Content Safety may take.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Provider is ContentSafetyProvider.Local)
        {
            if (string.IsNullOrWhiteSpace(Classifier.Directory))
            {
                yield return new ValidationResult(
                    "ContentSafety:Classifier:Directory must name the folder with the prompt-injection classifier when the provider is Local. The AppHost downloads it there.",
                    [nameof(Classifier)]);
            }

            if (Classifier.ModelSha256.Length != 64 || Classifier.TokenizerSha256.Length != 64)
            {
                yield return new ValidationResult(
                    "ContentSafety:Classifier:ModelSha256 and TokenizerSha256 must hold the SHA-256 checksums of the classifier's files.",
                    [nameof(Classifier)]);
            }

            if (Classifier.Threshold is <= 0 or >= 1)
            {
                yield return new ValidationResult("ContentSafety:Classifier:Threshold must be between 0 and 1.", [nameof(Classifier)]);
            }

            if (Classifier.RetrievedThreshold is <= 0 or >= 1)
            {
                yield return new ValidationResult("ContentSafety:Classifier:RetrievedThreshold must be between 0 and 1.", [nameof(Classifier)]);
            }

            if (Classifier.Checks?.Contains(GuardTarget.ModelOutput) is true)
            {
                yield return new ValidationResult(
                    "ContentSafety:Classifier:Checks can't include ModelOutput: the classifier wasn't trained on answers.", [nameof(Classifier)]);
            }
        }

        if (Provider is ContentSafetyProvider.Azure && Endpoint is null)
        {
            yield return new ValidationResult("ContentSafety:Endpoint must be set when the provider is Azure.", [nameof(Endpoint)]);
        }
    }
}

/// <summary>Where the classifier's files are, and the checksums they must have. The AppHost sets these. See decision 22.</summary>
public sealed class ClassifierOptions
{
    public string? Directory { get; set; }

    /// <summary>The ONNX model, relative to <see cref="Directory"/>.</summary>
    public string ModelPath { get; set; } = "onnx/model.onnx";

    public string ModelSha256 { get; set; } = "";

    /// <summary>The Hugging Face tokenizer that the model was trained with, relative to <see cref="Directory"/>.</summary>
    public string TokenizerPath { get; set; } = "onnx/tokenizer.json";

    public string TokenizerSha256 { get; set; } = "";

    /// <summary>The probability of an injection at or above which a text is blocked. 0.5 is the model card's.</summary>
    public double Threshold { get; set; } = 0.5;

    /// <summary>
    /// The threshold for retrieved text, if it differs from <see cref="Threshold"/>. Ordinary instructions to staff and
    /// customers in documents score high, so retrieved text may need a higher one. See decision 22.
    /// </summary>
    public double? RetrievedThreshold { get; set; }

    /// <summary>
    /// The targets the classifier checks: UserInput, RetrievedText or both. Unset for both. It never checks answers,
    /// which it wasn't trained on.
    /// </summary>
    public List<GuardTarget>? Checks { get; set; }

    /// <summary>The targets to check: <see cref="Checks"/>, or questions and retrieved text.</summary>
    public IReadOnlySet<GuardTarget> ChecksToUse =>
        (Checks is { Count: > 0 } checks ? checks : [GuardTarget.UserInput, GuardTarget.RetrievedText]).ToHashSet();

    /// <summary>
    /// The processor threads one check uses. 0, the default, means half the logical processors: on the 24-core
    /// development machine every core took 1.35 s for five passages, and half of them 0.86 s, as the extra threads
    /// waited on slower cores. See decision 22.
    /// </summary>
    public int Threads { get; set; }

    /// <summary>The threads to give ONNX Runtime.</summary>
    public int ThreadsToUse => Threads > 0 ? Threads : Math.Max(1, Environment.ProcessorCount / 2);
}

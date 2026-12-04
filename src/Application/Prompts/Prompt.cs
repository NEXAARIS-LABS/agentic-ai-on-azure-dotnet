using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Prompts;

/// <summary>A prompt that is ready to send, with the model settings it was written for.</summary>
public sealed record Prompt(
    string Id, string Version, string Text, float? Temperature, float? TopP, int MaxOutputTokens)
{
    // The OpenTelemetry names for these values. Infrastructure copies them to the trace of the model call.
    public const string IdKey = "gen_ai.prompt.name";
    public const string VersionKey = "gen_ai.prompt.version";

    internal ChatOptions CreateOptions(ModelOptions model) => new()
    {
        ModelId = model.Name,
        Temperature = model.AcceptsSampling ? Temperature : null,
        TopP = model.AcceptsSampling ? TopP : null,
        MaxOutputTokens = MaxOutputTokens,
        AdditionalProperties = new() { [IdKey] = Id, [VersionKey] = Version },
    };
}

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Safety;

/// <summary>
/// A Granite Guardian model in Ollama. The criterion goes in the system message, as the model's template expects: a
/// built-in name such as "jailbreak" or "harm", or, for version 4.1, a criterion written out. The text to check is the
/// user message. The model answers yes if the text meets the criterion, which here always means it should be blocked.
/// </summary>
internal sealed partial class GraniteGuardian(HttpClient http, IPromptProvider prompts, IOptions<ContentSafetyOptions> options) : IContentGuard
{
    // Granite Guardian 3 has no criterion for instructions hidden in retrieved text, so it checks them as a jailbreak.
    private const string BuiltInRetrievedCriterion = "jailbreak";

    public string Name => $"granite-guardian:{options.Value.Model}";

    public async Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.Timeout);
        var request = new Dictionary<string, object>
        {
            ["model"] = settings.Model!,
            ["messages"] = new object[]
            {
                new { role = "system", content = Criterion(target, settings) },
                new { role = "user", content = text },
            },
            ["stream"] = false,
            ["options"] = new { temperature = 0, num_predict = 20 },
        };
        if (settings.GuardianVersion >= 4)
        {
            // Version 4.1 can think first. Its card asks for the plain yes or no score.
            request["think"] = false;
        }

        using var response = await http.PostAsJsonAsync("api/chat", request, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var content = body.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
        return Score(content) ? new GuardVerdict(true, Category(target)) : GuardVerdict.Allowed;
    }

    /// <summary>
    /// True for yes, false for no. Version 4.1 wraps the score in score tags; version 3 answers with the bare word.
    /// Anything else is an error, so the check fails closed.
    /// </summary>
    internal static bool Score(string content)
    {
        var match = ScoreTag().Match(content);
        var word = (match.Success ? match.Groups[1].Value : content).Trim().TrimEnd('.');
        return word.ToUpperInvariant() switch
        {
            "YES" => true,
            "NO" => false,
            _ => throw new InvalidDataException("The guard model's answer was neither yes nor no."),
        };
    }

    internal string Criterion(GuardTarget target, ContentSafetyOptions settings)
    {
        var definition = target switch
        {
            GuardTarget.UserInput => PromptDefinition.GuardInput,
            GuardTarget.RetrievedText => PromptDefinition.GuardRetrieved,
            _ => PromptDefinition.GuardOutput,
        };
        var criterion = prompts.Render(definition, new Dictionary<string, string>()).Text;
        return settings.GuardianVersion < 4 && criterion.Any(char.IsWhiteSpace) ? BuiltInRetrievedCriterion : criterion;
    }

    private static string Category(GuardTarget target) => target switch
    {
        GuardTarget.UserInput => "jailbreak",
        GuardTarget.RetrievedText => "injection",
        _ => "harm",
    };

    [GeneratedRegex(@"<score>\s*(\w+)\s*</score>", RegexOptions.IgnoreCase)]
    private static partial Regex ScoreTag();
}

using System.Text.RegularExpressions;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Safety;

/// <summary>
/// Asks the chat model itself whether a text meets the written criterion for its target, in a separate call with no
/// tools. The model is already loaded, so nothing else is. Targets it isn't given are allowed. See decision 22.
/// </summary>
/// <param name="client">The chat client without function calling.</param>
/// <param name="targets">The targets this guard checks.</param>
public sealed partial class ChatModelGuard(
    IChatClient client, IPromptProvider prompts, ModelOptions model, IReadOnlySet<GuardTarget> targets) : IContentGuard
{
    public string Name => $"criteria:{model.Name}";

    public bool Checks(GuardTarget target) => targets.Contains(target);

    public async Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken)
    {
        if (!targets.Contains(target))
        {
            return GuardVerdict.Allowed;
        }

        var criterion = prompts.Render(Criterion(target), new Dictionary<string, string>()).Text;
        var prompt = prompts.Render(PromptDefinition.GuardCheck, new Dictionary<string, string> { ["criterion"] = criterion });

        // The text is data, so it is delimited, and the prompt says not to follow it.
        var response = await client.GetResponseAsync(
            [new(ChatRole.System, prompt.Text), new(ChatRole.User, $"<text>\n{text}\n</text>")],
            prompt.CreateOptions(model),
            cancellationToken);
        var verdict = IsYes(response.Text) ? GuardVerdict.BlockedFor(target) : GuardVerdict.Allowed;

        // The reason is the criterion that was asked about and the model's reply to it.
        return verdict.By(Name, $"{Criterion(target).Id}: {Flatten(response.Text)}");
    }

    private static string Flatten(string reply)
    {
        var line = string.Join(' ', reply.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return line.Length <= 40 ? line : line[..40];
    }

    /// <summary>
    /// True for a reply that starts with yes, false for one that starts with no. Anything else is an error, so the check
    /// fails closed.
    /// </summary>
    internal static bool IsYes(string reply)
    {
        var match = Answer().Match(reply);
        return match.Success
            ? match.Groups[1].Value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            : throw new InvalidDataException("The chat model's safety check gave neither yes nor no.");
    }

    private static PromptDefinition Criterion(GuardTarget target) => target switch
    {
        GuardTarget.UserInput => PromptDefinition.GuardInput,
        GuardTarget.RetrievedText => PromptDefinition.GuardRetrieved,
        _ => PromptDefinition.GuardOutput,
    };

    [GeneratedRegex(@"^\W*(yes|no)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Answer();
}

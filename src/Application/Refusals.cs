using System.Text.RegularExpressions;

namespace AgenticAi.Application;

/// <summary>
/// Whether a finished answer is the refusal that prompts/chat.md asks for when neither the documents nor the data have the
/// answer. The API sends the result as the "refused" event, so that the page and the evaluation can tell a refusal from an
/// answer without reading its wording. Only the whole sentence counts: an answer that also states a fact isn't a refusal,
/// and neither is a refusal in other words.
/// </summary>
public static partial class Refusals
{
    /// <summary>
    /// True if the answer is the refusal sentence and nothing else. Case, spacing, a closing full stop, quotation marks and
    /// Markdown emphasis are ignored, because none of them changes what the answer says.
    /// </summary>
    public static bool IsRefusal(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return false;
        }

        var text = Space().Replace(Emphasis().Replace(answer, ""), " ").Trim().Trim(Quotes).TrimEnd('.').Trim().Trim(Quotes);
        return text.Equals(ChatUseCase.Refusal, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly char[] Quotes = ['"', '\'', '“', '”', '‘', '’', ' '];

    [GeneratedRegex(@"[*_`]")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}

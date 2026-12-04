using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgenticAi.EvaluationTests;

/// <param name="Answer">Any of these in the reply makes it correct. Empty if the documents don't have the answer.</param>
internal sealed record GoldenQuestion(string Question, string? Source, string[]? Answer)
{
    public static IReadOnlyList<GoldenQuestion> Load(string folder) =>
        JsonSerializer.Deserialize<GoldenQuestion[]>(
            File.ReadAllText(Path.Combine(folder, "golden-set.json")), JsonSerializerOptions.Web)!;
}

internal sealed record Passage(int Number, string Source, string Text);

/// <summary>How the app did on one question.</summary>
internal sealed partial record Result(
    GoldenQuestion Question, string Reply, IReadOnlyList<Passage> Passages, TimeSpan Time)
{
    private const string Refusal = "not found in the documents";

    public bool IsAnswerable => Question.Answer is not null;

    /// <summary>The search returned a passage from the right document that holds the answer.</summary>
    public bool IsRetrieved => Passages.Any(passage => passage.Source == Question.Source && HasAnswer(passage.Text));

    /// <summary>The reply is right, or is a refusal when the documents don't have the answer.</summary>
    public bool IsCorrect => IsAnswerable ? HasAnswer(Reply) && !IsRefusal : IsRefusal && Cited.Count == 0;

    /// <summary>A passage that the reply cites holds the answer.</summary>
    public bool IsGrounded => Passages.Any(passage => Cited.Contains(passage.Number) && HasAnswer(passage.Text));

    public int Statements => Sentences.Length;

    public int CitedStatements => Sentences.Count(sentence => CitationNumber().IsMatch(sentence));

    private bool IsRefusal => Reply.Contains(Refusal, StringComparison.OrdinalIgnoreCase);

    private HashSet<int> Cited =>
        [.. CitationNumber().Matches(Reply).Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture))];

    private string[] Sentences => SentenceBreak().Split(Reply.Trim());

    private bool HasAnswer(string text) =>
        Question.Answer?.Any(answer => text.Contains(answer, StringComparison.OrdinalIgnoreCase)) is true;

    // A number in square brackets, also when there are several: [1, 2].
    [GeneratedRegex(@"(?<=\[[\d, ]*)\d+(?=[\d, ]*\])")]
    private static partial Regex CitationNumber();

    // A citation can come after the full stop.
    [GeneratedRegex(@"(?<=[.!?](?:\s*\[[\d, ]+\])*)\s+(?=[A-Z])")]
    private static partial Regex SentenceBreak();
}

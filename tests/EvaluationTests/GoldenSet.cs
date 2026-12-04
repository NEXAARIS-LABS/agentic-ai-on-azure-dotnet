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

internal sealed record Statement(string Text, string Support, int? Source);

/// <summary>How the app did on one question.</summary>
internal sealed partial record Result(
    GoldenQuestion Question,
    string Reply,
    IReadOnlyList<Passage> Passages,
    IReadOnlyList<Statement> Statements,
    TimeSpan AnswerTime,
    TimeSpan CitationTime)
{
    private const string Refusal = "not found in the documents";

    public bool IsAnswerable => Question.Answer is not null;

    /// <summary>The search returned a passage from the right document that holds the answer.</summary>
    public bool IsRetrieved => Passages.Any(passage => passage.Source == Question.Source && HasAnswer(passage.Text));

    /// <summary>The reply is right, or is a refusal when the documents don't have the answer.</summary>
    public bool IsCorrect => IsAnswerable ? HasAnswer(Reply) && !IsRefusal : IsRefusal && !Cited.Any();

    /// <summary>A passage that the reply cites holds the answer.</summary>
    public bool IsGrounded => Passages.Any(passage => Cited.Contains(passage.Number) && HasAnswer(passage.Text));

    /// <summary>A passage that the reply cites holds the answer, and is in the right document.</summary>
    public bool IsFromRightDocument => Passages.Any(passage =>
        Cited.Contains(passage.Number) && passage.Source == Question.Source && HasAnswer(passage.Text));

    public bool HasUnsupportedStatement => Statements.Any(statement => statement.Support is "Missing" or "NotChecked");

    private bool IsRefusal => Reply.Contains(Refusal, StringComparison.OrdinalIgnoreCase);

    private IEnumerable<int> Cited => Statements.Where(statement => statement.Source is not null).Select(statement => statement.Source!.Value);

    private bool HasAnswer(string text) =>
        Question.Answer?.Any(answer => Plain(text).Contains(answer, StringComparison.OrdinalIgnoreCase)) is true;

    // Some models write typographic spaces and apostrophes, which don't make an answer wrong.
    private static string Plain(string text) => Space().Replace(text, " ").Replace('’', '\'');

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}

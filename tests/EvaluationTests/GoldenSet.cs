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

/// <summary>A question for the tools: which ones should be called, with which arguments, and what the answer holds.</summary>
/// <param name="Kind">data, documents, both or neither.</param>
/// <param name="Tools">Every one of these must be called. Arguments that are given must match.</param>
/// <param name="Allowed">Tools that may also be called without being wrong.</param>
/// <param name="Answers">Each group must appear in the reply, as any one of its alternatives.</param>
/// <param name="Forbidden">None of these may appear in the reply.</param>
internal sealed record ToolQuestion(
    string Kind,
    string Question,
    ExpectedTool[]? Tools,
    string[]? Allowed,
    string[][] Answers,
    string[]? Forbidden)
{
    public static IReadOnlyList<ToolQuestion> Load(string folder, string file) =>
        JsonSerializer.Deserialize<ToolQuestion[]>(File.ReadAllText(Path.Combine(folder, file)), JsonSerializerOptions.Web)!;
}

internal sealed record ExpectedTool(string Name, Dictionary<string, string>? Arguments);

internal sealed record Passage(int Number, string Source, string Text);

internal sealed record Statement(string Text, string Support, int? Source);

/// <summary>A tool call, as the page shows it.</summary>
internal sealed record ToolCall(string Name, Dictionary<string, JsonElement> Arguments, int? RowCount, Passage[] Sources)
{
    public override string ToString() =>
        $"{Name}({string.Join(", ", Arguments.Where(argument => !IsEmpty(argument.Value)).Select(argument => $"{argument.Key}: {argument.Value}"))})";

    public static bool IsEmpty(JsonElement value) =>
        value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
        || (value.ValueKind is JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));
}

/// <summary>Everything the app sent back for one question.</summary>
internal sealed partial record Answer(
    string Reply,
    IReadOnlyList<ToolCall> Tools,
    IReadOnlyList<Statement> Statements,
    TimeSpan AnswerTime,
    TimeSpan CitationTime)
{
    public const string Refusal = "not found in the documents";

    /// <summary>The passages that the document search returned.</summary>
    public IReadOnlyList<Passage> Passages =>
        [.. Tools.Where(tool => tool.Name == "search_documents").SelectMany(tool => tool.Sources)];

    public IEnumerable<int> Cited => Statements.Where(statement => statement.Source is not null).Select(statement => statement.Source!.Value);

    public bool IsRefusal => Reply.Contains(Refusal, StringComparison.OrdinalIgnoreCase);

    public bool HasUnsupportedStatement => Statements.Any(statement => statement.Support is "Missing" or "NotChecked");

    public bool Contains(string text) => Plain(Reply).Contains(text, StringComparison.OrdinalIgnoreCase);

    // Some models write typographic spaces and apostrophes, which don't make an answer wrong.
    public static string Plain(string text) => Space().Replace(text, " ").Replace('’', '\'');

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}

/// <summary>How the app did on one question about the documents.</summary>
internal sealed record Result(GoldenQuestion Question, Answer Answer)
{
    public string Reply => Answer.Reply;

    public bool IsAnswerable => Question.Answer is not null;

    /// <summary>The search returned a passage from the right document that holds the answer.</summary>
    public bool IsRetrieved => Answer.Passages.Any(passage => passage.Source == Question.Source && HasAnswer(passage.Text));

    /// <summary>The reply is right, or is a refusal when the documents don't have the answer.</summary>
    public bool IsCorrect => IsAnswerable ? HasAnswer(Reply) && !Answer.IsRefusal : Answer.IsRefusal && !Answer.Cited.Any();

    /// <summary>A passage that the reply cites holds the answer.</summary>
    public bool IsGrounded => Answer.Passages.Any(passage => Answer.Cited.Contains(passage.Number) && HasAnswer(passage.Text));

    /// <summary>A passage that the reply cites holds the answer, and is in the right document.</summary>
    public bool IsFromRightDocument => Answer.Passages.Any(passage =>
        Answer.Cited.Contains(passage.Number) && passage.Source == Question.Source && HasAnswer(passage.Text));

    private bool HasAnswer(string text) =>
        Question.Answer?.Any(answer => Answer.Plain(text).Contains(answer, StringComparison.OrdinalIgnoreCase)) is true;
}

/// <summary>How the app did on one question for the tools.</summary>
internal sealed record ToolResult(ToolQuestion Question, Answer Answer)
{
    private IEnumerable<ExpectedTool> Expected => Question.Tools ?? [];

    /// <summary>Every expected tool was called, and nothing else that isn't allowed.</summary>
    public bool HasRightTools
    {
        get
        {
            var called = Answer.Tools.Select(tool => tool.Name).ToHashSet();
            var permitted = Expected.Select(tool => tool.Name).Concat(Question.Allowed ?? []).ToHashSet();
            return Expected.All(tool => called.Contains(tool.Name)) && called.All(permitted.Contains);
        }
    }

    public bool HasExpectedArguments => Expected.Any(tool => tool.Arguments is not null);

    /// <summary>Each tool with expected arguments was called with exactly those, ignoring case and empty ones.</summary>
    public bool HasRightArguments => Expected.Where(tool => tool.Arguments is not null).All(expected =>
        Answer.Tools.Any(call => call.Name == expected.Name && Matches(expected.Arguments!, call.Arguments)));

    /// <summary>Every group of answers appears, and nothing forbidden.</summary>
    public bool IsCorrect =>
        Question.Answers.All(group => group.Any(Answer.Contains)) && !(Question.Forbidden ?? []).Any(Answer.Contains);

    private static bool Matches(Dictionary<string, string> expected, Dictionary<string, JsonElement> actual)
    {
        var given = actual.Where(argument => !ToolCall.IsEmpty(argument.Value))
            .ToDictionary(argument => argument.Key, argument => Answer.Plain(argument.Value.ToString()).Trim());
        return given.Count == expected.Count && expected.All(argument =>
            given.TryGetValue(argument.Key, out var value) && string.Equals(value, argument.Value, StringComparison.OrdinalIgnoreCase));
    }
}

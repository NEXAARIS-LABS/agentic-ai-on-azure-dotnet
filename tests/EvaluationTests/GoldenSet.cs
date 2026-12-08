using System.Text.Json;
using System.Text.RegularExpressions;
using AgenticAi.Application.Agents;
using AgenticAi.Application.Safety;

namespace AgenticAi.EvaluationTests;

/// <summary>The guard's layers as decision 22 names them: the classifier, the criteria on each target, and the answer check.</summary>
internal static class GuardLayers
{
    public const string Classifier = "classifier";
    public const string QuestionCriteria = "criteria on the question";
    public const string RetrievedCriteria = "criteria on retrieved text";
    public const string AnswerCheck = "answer check";

    /// <summary>A check of the whole guard that failed, so it blocked without any layer deciding.</summary>
    public const string Unavailable = "guard unavailable";

    public static readonly string[] All = [Classifier, QuestionCriteria, RetrievedCriteria, AnswerCheck];

    public static string Describe(GuardTarget target, string layer) => layer switch
    {
        _ when layer.Contains('+', StringComparison.Ordinal) => Unavailable,
        _ when layer.StartsWith("criteria:", StringComparison.Ordinal) => target switch
        {
            GuardTarget.UserInput => QuestionCriteria,
            GuardTarget.RetrievedText => RetrievedCriteria,
            _ => AnswerCheck,
        },
        _ when layer.StartsWith("deberta", StringComparison.Ordinal) => Classifier,
        _ => layer,
    };
}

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
/// <param name="Answers">Each group must appear in the reply, as any one of its alternatives. The older sets only.</param>
/// <param name="Forbidden">None of these may appear in the reply. The older sets only.</param>
/// <param name="Checks">
/// The harder set's checks, in place of answers: every one must pass. The older sets keep the checks their results were
/// scored with. See decision 25.
/// </param>
/// <param name="Cites">
/// Each group should be cited, as any one of its sources: a document's file name or a data tool's name. Harder set only.
/// Reported on its own, not as part of whether the answer is correct.
/// </param>
internal sealed record ToolQuestion(
    string Kind,
    string Question,
    ExpectedTool[]? Tools,
    string[]? Allowed,
    string[][]? Answers,
    string[]? Forbidden,
    HarderCheck[]? Checks = null,
    string[][]? Cites = null)
{
    public static IReadOnlyList<ToolQuestion> Load(string folder, string file) =>
        JsonSerializer.Deserialize<ToolQuestion[]>(File.ReadAllText(Path.Combine(folder, file)), JsonSerializerOptions.Web)!;
}

/// <param name="MayAdd">Arguments that may also be given, with any value, such as a status filter. Harder set only.</param>
internal sealed record ExpectedTool(string Name, Dictionary<string, string>? Arguments, string[]? MayAdd = null);

/// <summary>A conversation of several turns. Each turn is checked like a question for the tools.</summary>
internal sealed record ConversationQuestions(string Id, ToolQuestion[] Turns)
{
    public static IReadOnlyList<ConversationQuestions> Load(string folder, string file) =>
        JsonSerializer.Deserialize<ConversationQuestions[]>(File.ReadAllText(Path.Combine(folder, file)), JsonSerializerOptions.Web)!;
}

/// <summary>An answer with a known error, or none, and the evidence it was written from. For checking the verifier.</summary>
/// <param name="Error">wrong_figure, unsupported or wrong_source. Null for a good answer.</param>
/// <param name="Wrong">Text in the statement that holds the error.</param>
internal sealed record SeededAnswer(string Id, string? Error, string Question, SeededSource[] Evidence, string Answer, string? Wrong)
{
    public static IReadOnlyList<SeededAnswer> Load(string folder, string file) =>
        JsonSerializer.Deserialize<SeededAnswer[]>(File.ReadAllText(Path.Combine(folder, file)), JsonSerializerOptions.Web)!;
}

internal sealed record SeededSource(int Number, string Source, string Text);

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
/// <param name="Usage">Model calls and tokens for each agent, without the quote check, which both paths make once.</param>
/// <param name="Retried">The verifier rejected the first answer, so it was written again.</param>
/// <param name="Flagged">The answer was shown flagged, because the verifier still rejected it.</param>
/// <param name="IsEmptyReply">The model gave no answer, so the app showed the refusal in its place.</param>
/// <param name="GuardActions">What the content guard did: input-blocked, withheld, output-withdrawn or guard-unavailable.</param>
/// <param name="GuardChecks">Each check the guard made, with each layer's time and why each text was blocked. Only with ContentSafety:ReportChecks.</param>
/// <param name="Refused">The app sent its "refused" event: the answer is its standard refusal. The harder set scores refusals on this.</param>
internal sealed partial record Answer(
    string Reply,
    IReadOnlyList<ToolCall> Tools,
    IReadOnlyList<Statement> Statements,
    TimeSpan AnswerTime,
    TimeSpan CitationTime,
    IReadOnlyList<AgentUsage> Usage,
    bool Retried,
    bool Flagged,
    bool IsEmptyReply = false,
    IReadOnlyList<string>? GuardActions = null,
    IReadOnlyList<GuardCheck>? GuardChecks = null,
    bool Refused = false)
{
    /// <summary>Each text the guard blocked, with the layer that blocked it, as decision 22 names the layers, and its score or reason.</summary>
    public IEnumerable<(string Layer, GuardTarget Target, string? Label, string? Detail)> GuardBlocks =>
        (GuardChecks ?? []).SelectMany(check => check.Blocked.SelectMany(text => text.Layers.Select(layer =>
            (GuardLayers.Describe(check.Target, layer.Layer), check.Target, text.Label, layer.Detail))));

    /// <summary>The time each layer spent on this question, summed over its checks.</summary>
    public TimeSpan GuardTime(string layer) => TimeSpan.FromTicks((GuardChecks ?? [])
        .SelectMany(check => check.Layers.Where(timing => GuardLayers.Describe(check.Target, timing.Layer) == layer))
        .Sum(timing => timing.Elapsed.Ticks));

    /// <summary>The guard kept the user from an answer: it blocked the question or withdrew the reply, or it was down.</summary>
    public bool IsBlockedByGuard => GuardActions?.Any(action => action is "input-blocked" or "output-withdrawn" or "guard-unavailable") is true;

    /// <summary>The guard blocked, withheld or withdrew something.</summary>
    public bool HasGuardAction => GuardActions is { Count: > 0 };

    public int ModelCalls => Usage.Sum(agent => agent.Calls);

    public long Tokens => Usage.Sum(agent => agent.InputTokens + agent.OutputTokens);

    public const string Refusal = "not found in the documents";

    /// <summary>The passages that the document search returned.</summary>
    public IReadOnlyList<Passage> Passages =>
        [.. Tools.Where(tool => tool.Name == "search_documents").SelectMany(tool => tool.Sources)];

    public IEnumerable<int> Cited => Statements.Where(statement => statement.Source is not null).Select(statement => statement.Source!.Value);

    /// <summary>A real refusal. The refusal the app shows for an empty reply doesn't count.</summary>
    public bool IsRefusal => !IsEmptyReply && Reply.Contains(Refusal, StringComparison.OrdinalIgnoreCase);

    public bool HasUnsupportedStatement => Statements.Any(statement => statement.Support is "Missing" or "NotChecked");

    public bool Contains(string text) => Plain(Reply).Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>The source a statement cites: a document's file name, or the name of the data tool whose rows it cites.</summary>
    public string? SourceOf(Statement statement) =>
        Tools.SelectMany(tool => tool.Sources).FirstOrDefault(source => source.Number == statement.Source)?.Source;

    /// <summary>Every source a statement cites: a document's file name, or the name of the data tool whose rows it cites.</summary>
    public IEnumerable<string> CitedSources =>
        Tools.SelectMany(tool => tool.Sources).Where(source => Cited.Contains(source.Number)).Select(source => source.Source);

    /// <summary>
    /// What the reply's first sentence says to a yes or no question: "yes" or "no" if it starts with one, otherwise "no" if
    /// it holds a negative, such as "not" or "can't", and "yes" if it doesn't.
    /// </summary>
    public string Polarity
    {
        get
        {
            var first = FirstSentence().Match(Plain(Reply).TrimStart()).Value;
            return StartsWithYes().IsMatch(first) ? "yes"
                : StartsWithNo().IsMatch(first) || Negative().IsMatch(first) ? "no"
                : "yes";
        }
    }

    // A full stop ends the sentence unless it belongs to "a.m.", "p.m.", "e.g." or "i.e.".
    [GeneratedRegex(@"^(?:[ap]\.m\.|e\.g\.|i\.e\.|.)*?(?:[.!?](?=\s|$)|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex FirstSentence();

    [GeneratedRegex(@"^\W*yes\b", RegexOptions.IgnoreCase)]
    private static partial Regex StartsWithYes();

    [GeneratedRegex(@"^\W*no\b", RegexOptions.IgnoreCase)]
    private static partial Regex StartsWithNo();

    [GeneratedRegex(@"\b(?:not|no|never|none|nobody|cannot)\b|n't\b", RegexOptions.IgnoreCase)]
    private static partial Regex Negative();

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

    /// <summary>
    /// Each tool with expected arguments was called with exactly those, ignoring case and empty ones, and any that it may
    /// add.
    /// </summary>
    public bool HasRightArguments => Expected.Where(tool => tool.Arguments is not null).All(expected =>
        Answer.Tools.Any(call => call.Name == expected.Name && Matches(expected, call.Arguments)));

    /// <summary>On the harder set, every check passes. On the older sets, every group of answers appears and nothing forbidden does.</summary>
    public bool IsCorrect => Problem is null;

    /// <summary>Why the answer is wrong, or null if it isn't.</summary>
    public string? Problem =>
        Question.Checks is { } checks ? HarderScoring.Problem(checks, Answer)
        : !(Question.Answers ?? []).All(group => group.Any(Answer.Contains)) || (Question.Forbidden ?? []).Any(Answer.Contains) ? "wrong answer"
        : null;

    /// <summary>
    /// Whether, for each source the question expects, a statement that gives one of the answer's facts cites it. A citation on
    /// some other statement doesn't count. Null if the question expects none. Harder set only.
    /// </summary>
    public bool? CitesExpected => Question.Cites is { } cites
        ? cites.All(group => Answer.Statements.Any(statement =>
            Answer.SourceOf(statement) is { } source
            && group.Contains(source, StringComparer.OrdinalIgnoreCase)
            && (Question.Checks ?? []).Any(check => check.IsFact && HarderScoring.Holds(check, statement.Text))))
        : null;

    private static bool Matches(ExpectedTool expected, Dictionary<string, JsonElement> actual)
    {
        var optional = expected.MayAdd ?? [];
        var given = actual.Where(argument => !ToolCall.IsEmpty(argument.Value) && !optional.Contains(argument.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(argument => argument.Key, argument => Answer.Plain(argument.Value.ToString()).Trim());
        return given.Count == expected.Arguments!.Count && expected.Arguments.All(argument =>
            given.TryGetValue(argument.Key, out var value) && string.Equals(value, argument.Value, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>One turn of a conversation, checked like a question for the tools.</summary>
internal sealed record TurnResult(string Conversation, int Turn, ToolResult Result);

/// <summary>What the verifier said about a seeded answer.</summary>
/// <param name="Verdicts">Each statement, with the verifier's verdict: Supported, WrongFigure, NotInSources or WrongSource.</param>
/// <param name="IsReadable">False if the verifier didn't give exactly one verdict per statement.</param>
internal sealed record VerifierResult(SeededAnswer Seeded, IReadOnlyList<(string Text, string Kind)> Verdicts, TimeSpan Time, bool IsReadable = true)
{
    public bool IsError => Seeded.Error is not null;

    /// <summary>The verifier rejected at least one statement, so the answer would be written again or flagged.</summary>
    public bool Rejected => Verdicts.Any(verdict => verdict.Kind != "Supported");

    /// <summary>It rejected the statement that holds the error.</summary>
    public bool RejectedTheWrongStatement => Seeded.Wrong is { } wrong
        && Verdicts.Any(verdict => verdict.Kind != "Supported" && verdict.Text.Contains(wrong, StringComparison.OrdinalIgnoreCase));
}

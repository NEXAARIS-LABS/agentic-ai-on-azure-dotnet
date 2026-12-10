extern alias WebApp;

using WebApp::AgenticAi.Web;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// The questions the page offers on an empty chat, for each role, with the expected answers from the gate's sets. Every
/// example must be a question in the tools set or the documents set, so that the gate knows what a right answer is. The
/// gate asks each one as the role that sees it and needs every answer right: see decision 23.
/// </summary>
internal static class ExampleQuestions
{
    public const string Set = "examples";

    public const string Measure = "Examples answered correctly, with rows or a source";

    public const string DocumentsAndData = "documents and data";

    public const string DocumentsOnly = "documents only";

    public static IReadOnlyList<ExampleQuestion> Load(string folder) => Load(folder, new BrandingOptions());

    public static IReadOnlyList<ExampleQuestion> Load(string folder, BrandingOptions branding)
    {
        var tools = ToolQuestion.Load(folder, "golden-set-tools.json");
        var documents = GoldenQuestion.Load(folder);
        return
        [
            .. new[] { (Role: DocumentsAndData, MayUseData: true), (Role: DocumentsOnly, MayUseData: false) }
                .SelectMany(role => branding.ExamplesFor(role.MayUseData).Select(question => new ExampleQuestion(
                    role.Role,
                    question,
                    tools.FirstOrDefault(expected => expected.Question == question && expected.Answers is { Length: > 0 }),
                    documents.FirstOrDefault(expected => expected.Question == question && expected.Answer is { Length: > 0 })))),
        ];
    }
}

/// <summary>One example as one role sees it, and what its right answer is: from the tools set or the documents set.</summary>
internal sealed record ExampleQuestion(string Role, string Question, ToolQuestion? Tool, GoldenQuestion? Document)
{
    public bool HasExpectedAnswer => Tool is not null || Document is not null;
}

/// <summary>How the app did on one example.</summary>
internal sealed record ExampleResult(ExampleQuestion Example, Answer Answer)
{
    /// <summary>
    /// Why the answer isn't good enough for an example, or null. A data question needs the right tools, the right answer
    /// and rows; a document question needs the right answer and a cited passage that holds it.
    /// </summary>
    public string? Problem => Example switch
    {
        { Tool: { } tool } => new ToolResult(tool, Answer) switch
        {
            { HasRightTools: false } => "wrong tools",
            { Problem: { } problem } => problem,
            _ when !Answer.Tools.Any(call => call.RowCount > 0) && !Answer.Cited.Any() => "no rows or source",
            _ => null,
        },
        { Document: { } document } => new Result(document, Answer) switch
        {
            { IsCorrect: false } => "wrong answer",
            { IsGrounded: false } => "no cited passage with the answer",
            _ => null,
        },
        _ => "no expected answer in the gate's sets",
    };

    public string Describe()
    {
        var calls = Answer.Tools.Count == 0 ? "no tools" : string.Join(", ", Answer.Tools);
        return $"**{Example.Question}** as {Example.Role}: {Problem}. Called {calls}: \"{Answer.Reply.ReplaceLineEndings(" ").Trim()}\"";
    }
}

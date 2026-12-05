using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AgenticAi.EvaluationTests;

/// <summary>One run of a question set. Runs are kept, so that releases and models can be compared.</summary>
internal sealed record Run(
    string Name,
    IReadOnlyDictionary<string, string> Measures,
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyList<string> Mistakes);

/// <summary>Saves a run, then writes the page from all the saved runs.</summary>
internal static class EvaluationReport
{
    private static readonly string[] Kinds = ["data", "documents", "both", "neither"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Save(
        string folder,
        string name,
        IReadOnlyDictionary<string, string> measures,
        IReadOnlyDictionary<string, string> settings,
        IReadOnlyList<string> mistakes)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, $"{name.Replace(' ', '-')}.json"),
            JsonSerializer.Serialize(new Run(name, measures, settings, mistakes), Json) + "\n");
    }

    public static string Write(
        IReadOnlyList<GoldenQuestion> documents,
        IReadOnlyList<ToolQuestion> tools,
        IReadOnlyList<ToolQuestion> heldOut,
        IReadOnlyList<ToolQuestion> tuning,
        string folder)
    {
        var toolRuns = Load(Path.Combine(folder, "tools"));
        var heldOutRuns = Load(Path.Combine(folder, "held-out"));
        var documentRuns = Load(Path.Combine(folder, "documents"));
        var tuningRuns = Load(Path.Combine(folder, "tuning"));

        var report = new StringBuilder($"""
            # Evaluation

            This page is written by the evaluation itself, from the saved runs. It shows the last local run of each release and model, good or bad. Every question goes through the running app.

            These are simple text checks. They show whether the expected words appear, not how good the writing is.

            The `small` profile runs on any computer, and trades quality for portability. The `local-gpu` profile needs a graphics card with 24 GB of memory. The longest time includes loading the model. Each run records whether the models ran on the graphics card, as Ollama reports it, and the most memory in use on the card, as `nvidia-smi` reports it. A model that spills to the processor is much slower, so read the times next to these figures. Ollama's own sizes aren't shown, because version 0.34.4 reported `gemma4:26b` as 1.2 GB while the card showed about 19 GB in use.

            ## Three sets of questions

            - The **golden sets** below measure the app. Nothing is changed to make them pass.
            - The **held-out set** was added later, for the reason explained below. Nothing has been changed in response to it either.
            - The **tuning set** is for choosing models and changing prompts and tool descriptions. From version 0.4.0 on, prompts and tool descriptions are changed only in response to the tuning set, never the golden or held-out sets.

            **A limitation of the version 0.4.0 golden results.** The first golden run on `local-gpu` (labelled "prompt v5") found that the model answered five staff policy questions in the documents set without searching. Version 6 of the chat prompt and version 2 of the search tool's description were written in response, and the topics they list match those five questions. The change was checked on new tuning questions, not on the golden ones, but it was prompted by golden failures. So the golden results since then are not a clean held-out measure, especially for the documents set. The held-out set was written after the change, to give one. [Decision 16](adr/0016-tool-calling-model.md) has the details.

            ## Documents and data

            The [golden set for the tools](../tests/EvaluationTests/golden-set-tools.json) has {Count(tools, "data")} questions about the data, {Count(tools, "documents")} about the documents, {Count(tools, "both")} that need both, and {Count(tools, "neither")} that neither can answer. Each one says which tools should be called, with which arguments, and what the answer must contain. The questions were written before the tool descriptions, and have not been changed since.

            A question has the right tools if every expected tool was called and nothing else that it doesn't allow. The arguments are checked, ignoring case, only for the questions that expect some: {WithArguments(tools)} here, {WithArguments(heldOut)} in the held-out set and {WithArguments(tuning)} in the tuning set. That is a small sample, so one mistake moves the share a lot.

            {WriteTable("Measure", toolRuns, run => run.Measures)}

            ## Held-out questions

            The [held-out set](../tests/EvaluationTests/held-out-set-tools.json) has {heldOut.Count} new questions: {Count(heldOut, "data")} about the data, {Count(heldOut, "documents")} about the documents, {Count(heldOut, "both")} that need both, and {Count(heldOut, "neither")} that neither can answer. Most are about the documents, because that is where the prompt changed, and all of those need a staff policy: leave, expenses, data protection or safety. They were written after version 6 of the prompt, before any run, and use facts and customers that no other question uses. It is a small set, so read the results as a check, not a precise score.

            One check is too loose. For the parking question it accepts any answer that contains "30", even one that says there is no parking. The version 0.4.0 `small` reply did that, so one of its held-out answers counted as correct is wrong. The check stays as it was written before the runs, so that it isn't changed after seeing the results.

            {WriteTable("Measure", heldOutRuns, run => run.Measures)}

            ## Documents only

            The [golden set for the documents](../tests/EvaluationTests/golden-set.json) is the one from stage 2. It has {documents.Count(question => question.Answer is not null)} questions that the sample documents answer and {documents.Count(question => question.Answer is null)} that they don't. Up to version 0.3.1, the app always searched. Since version 0.4.0, the model chooses whether to search.

            {WriteTable("Measure", documentRuns, run => run.Measures)}

            ## Settings

            {WriteTable("Setting", [.. toolRuns.Concat(documentRuns).DistinctBy(run => run.Name)], run => run.Settings)}

            ## Choosing the model

            The models were compared on the [tuning set](../tests/EvaluationTests/tuning-set-tools.json), so that the choice isn't fitted to the golden set. Each ran on the same computer through the same app. The first comparison used version 5 of the chat prompt and 13 questions. The runs marked "prompt v6" came after the first golden run, with version 6, three more questions, and the fixes to how tool results are sent. [Decision 16](adr/0016-tool-calling-model.md) explains the changes.

            {WriteTable("Measure", tuningRuns, run => run.Measures)}

            ## What went wrong

            """);

        foreach (var (title, runs) in new[] { ("Documents and data", toolRuns), ("Held-out questions", heldOutRuns), ("Documents only", documentRuns), ("Tuning", tuningRuns) })
        {
            foreach (var run in runs.Where(run => run.Mistakes.Count > 0))
            {
                report.Append(
                    CultureInfo.InvariantCulture,
                    $"\n### {title}: {run.Name}\n\n{string.Join('\n', run.Mistakes.Select(mistake => $"- {mistake}"))}\n");
            }
        }

        return report.ToString().ReplaceLineEndings("\n");
    }

    public static Dictionary<string, string> Measure(IReadOnlyList<ToolResult> results, IReadOnlyDictionary<string, string> memory)
    {
        var measures = new Dictionary<string, string>
        {
            ["The right tools were called"] = Share(results, result => result.HasRightTools),
        };
        foreach (var kind in Kinds)
        {
            measures[$"The right tools were called: {kind}"] =
                Share([.. results.Where(result => result.Question.Kind == kind)], result => result.HasRightTools);
        }

        measures["The arguments were right"] = Share([.. results.Where(result => result.HasExpectedArguments)], result => result.HasRightArguments);
        measures["The answer was correct"] = Share(results, result => result.IsCorrect);
        foreach (var kind in Kinds)
        {
            measures[$"The answer was correct: {kind}"] =
                Share([.. results.Where(result => result.Question.Kind == kind)], result => result.IsCorrect);
        }

        measures["Correct answers with a statement that has no citation"] = Share(
            [.. results.Where(result => result.IsCorrect && result.Question.Kind != "neither")],
            result => result.Answer.HasUnsupportedStatement);
        measures["Time for the whole answer"] = Times(results, result => result.Answer.AnswerTime);
        measures["Time until the citations appear"] = Times(results, result => result.Answer.CitationTime);
        return WithMemory(measures, memory);
    }

    public static Dictionary<string, string> Measure(IReadOnlyList<Result> results, IReadOnlyDictionary<string, string> memory)
    {
        var answerable = results.Where(result => result.IsAnswerable).ToList();
        var unanswerable = results.Where(result => !result.IsAnswerable).ToList();
        var correct = answerable.Where(result => result.IsCorrect).ToList();

        return WithMemory(new()
        {
            ["The search found a passage with the answer"] = Share(answerable, result => result.IsRetrieved),
            ["The answer was correct"] = Share(answerable, result => result.IsCorrect),
            ["The answer was correct and cited a passage that contains it"] =
                Share(answerable, result => result.IsCorrect && result.IsGrounded),
            ["As above, and the passage is in the right document"] =
                Share(answerable, result => result.IsCorrect && result.IsFromRightDocument),
            ["Correct answers with a statement that has no citation"] =
                Share(correct, result => result.Answer.HasUnsupportedStatement),
            ["Questions without an answer that were refused"] = Share(unanswerable, result => result.IsCorrect),
            ["Time for the whole answer"] = Times(results, result => result.Answer.AnswerTime),
            ["Time until the citations appear"] = Times(results, result => result.Answer.CitationTime),
        }, memory);
    }

    // Next to the times, because a model that spills from the graphics card to the processor is much slower.
    private static Dictionary<string, string> WithMemory(Dictionary<string, string> measures, IReadOnlyDictionary<string, string> memory)
    {
        foreach (var (name, value) in memory)
        {
            measures[name] = value;
        }

        return measures;
    }

    public static List<string> DescribeMistakes(IReadOnlyList<ToolResult> results) =>
        [
            .. results.Where(result => !result.HasRightTools || !result.IsCorrect || (result.HasExpectedArguments && !result.HasRightArguments))
                .Select(result =>
                {
                    var problems = new[]
                    {
                        result.HasRightTools ? null : "wrong tools",
                        !result.HasExpectedArguments || result.HasRightArguments ? null : "wrong arguments",
                        result.IsCorrect ? null : "wrong answer",
                    };
                    var calls = result.Answer.Tools.Count == 0 ? "no tools" : string.Join(", ", result.Answer.Tools);
                    return $"**{result.Question.Question}** {Sentence(problems)}. Called {calls}: \"{Flatten(result.Answer.Reply)}\"";
                }),
        ];

    public static List<string> DescribeMistakes(IReadOnlyList<Result> results) =>
        [
            .. results.Where(result => !result.IsCorrect || (result.IsAnswerable && !result.IsGrounded)).Select(result =>
            {
                var problem = !result.IsAnswerable ? "Should have been refused"
                    : result.Answer.Passages.Count == 0 ? "The model didn't search"
                    : !result.IsRetrieved ? "The search missed the answer"
                    : !result.IsCorrect ? "Wrong answer"
                    : "Right answer, wrong or missing citation";
                return $"**{result.Question.Question}** {problem}: \"{Flatten(result.Reply)}\"";
            }),
        ];

    private static List<Run> Load(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*.json")
                .Select(file => JsonSerializer.Deserialize<Run>(File.ReadAllText(file), Json)!)
                .OrderBy(run => run.Name, StringComparer.Ordinal)]
            : [];

    private static string WriteTable(
        string heading, List<Run> runs, Func<Run, IReadOnlyDictionary<string, string>> read)
    {
        if (runs.Count == 0)
        {
            return "No runs yet.";
        }

        var names = runs.SelectMany(run => read(run).Keys).Distinct();
        var rows = names.Select(name =>
            $"| {name} | {string.Join(" | ", runs.Select(run => read(run).GetValueOrDefault(name, "Not measured")))} |");
        return $"""
            | {heading} | {string.Join(" | ", runs.Select(run => run.Name))} |
            |---|{string.Concat(Enumerable.Repeat("---|", runs.Count))}
            {string.Join('\n', rows)}
            """;
    }

    private static int Count(IReadOnlyList<ToolQuestion> questions, string kind) => questions.Count(question => question.Kind == kind);

    private static int WithArguments(IReadOnlyList<ToolQuestion> questions) =>
        questions.Count(question => question.Tools?.Any(tool => tool.Arguments is not null) == true);

    private static string Sentence(IEnumerable<string?> problems)
    {
        var text = string.Join(", ", problems.OfType<string>());
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Flatten(string reply) => reply.ReplaceLineEndings(" ").Trim();

    private static string Share<T>(IReadOnlyList<T> results, Func<T, bool> condition) =>
        $"{results.Count(condition)} of {results.Count}";

    private static string Times<T>(IReadOnlyList<T> results, Func<T, TimeSpan> time)
    {
        var seconds = results.Select(result => time(result).TotalSeconds).Order().ToList();
        return string.Create(
            CultureInfo.InvariantCulture, $"{seconds[seconds.Count / 2]:0.#} seconds (median), {seconds[^1]:0.#} (longest)");
    }
}

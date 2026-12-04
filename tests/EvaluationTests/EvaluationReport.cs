using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AgenticAi.EvaluationTests;

/// <summary>One run of the golden set. Runs are kept, so that releases and models can be compared.</summary>
internal sealed record Run(
    string Name,
    IReadOnlyDictionary<string, string> Measures,
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyList<string> Mistakes);

/// <summary>Saves a run, then writes the page from all the saved runs.</summary>
internal static class EvaluationReport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Save(
        string name, IReadOnlyList<Result> results, IReadOnlyDictionary<string, string> settings, string folder)
    {
        var run = new Run(name, Measure(results), settings, DescribeMistakes(results));

        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, $"{name.Replace(' ', '-')}.json"), JsonSerializer.Serialize(run, Json) + "\n");
    }

    public static string Write(IReadOnlyList<GoldenQuestion> questions, string folder)
    {
        var runs = Directory.EnumerateFiles(folder, "*.json")
            .Select(file => JsonSerializer.Deserialize<Run>(File.ReadAllText(file), Json)!)
            .OrderBy(run => run.Name, StringComparer.Ordinal)
            .ToList();

        var report = new StringBuilder($"""
            # Evaluation

            This page is written by the evaluation itself. It shows the last local run of each release and model, good or bad.

            The [golden set](../tests/EvaluationTests/golden-set.json) has {questions.Count(question => question.Answer is not null)} questions that the sample documents answer and {questions.Count(question => question.Answer is null)} that they don't. Every question goes through the running app.

            ## Result

            {WriteTable("Measure", runs, run => run.Measures)}

            These are simple text checks. They show whether the expected words appear, not how good the writing is.

            The `small` profile runs on any computer, and trades quality for portability. The `local-gpu` profile needs a graphics card with 24 GB of memory. The longest time includes loading the model.

            ## Settings

            {WriteTable("Setting", runs, run => run.Settings)}

            ## What went wrong

            """);

        foreach (var run in runs.Where(run => run.Mistakes.Count > 0))
        {
            report.Append(
                CultureInfo.InvariantCulture,
                $"\n### {run.Name}\n\n{string.Join('\n', run.Mistakes.Select(mistake => $"- {mistake}"))}\n");
        }

        return report.ToString().ReplaceLineEndings("\n");
    }

    private static string WriteTable(
        string heading, List<Run> runs, Func<Run, IReadOnlyDictionary<string, string>> read)
    {
        var names = runs.SelectMany(run => read(run).Keys).Distinct();
        var rows = names.Select(name =>
            $"| {name} | {string.Join(" | ", runs.Select(run => read(run).GetValueOrDefault(name, "Not measured")))} |");
        return $"""
            | {heading} | {string.Join(" | ", runs.Select(run => run.Name))} |
            |---|{string.Concat(Enumerable.Repeat("---|", runs.Count))}
            {string.Join('\n', rows)}
            """;
    }

    private static Dictionary<string, string> Measure(IReadOnlyList<Result> results)
    {
        var answerable = results.Where(result => result.IsAnswerable).ToList();
        var unanswerable = results.Where(result => !result.IsAnswerable).ToList();
        var correct = answerable.Where(result => result.IsCorrect).ToList();

        return new()
        {
            ["The search found a passage with the answer"] = Share(answerable, result => result.IsRetrieved),
            ["The answer was correct"] = Share(answerable, result => result.IsCorrect),
            ["The answer was correct and cited a passage that contains it"] =
                Share(answerable, result => result.IsCorrect && result.IsGrounded),
            ["As above, and the passage is in the right document"] =
                Share(answerable, result => result.IsCorrect && result.IsFromRightDocument),
            ["Correct answers with a statement that has no citation"] =
                Share(correct, result => result.HasUnsupportedStatement),
            ["Questions without an answer that were refused"] = Share(unanswerable, result => result.IsCorrect),
            ["Time for the whole answer"] = Times(results, result => result.AnswerTime),
            ["Time until the citations appear"] = Times(results, result => result.CitationTime),
        };
    }

    private static List<string> DescribeMistakes(IReadOnlyList<Result> results) =>
        [
            .. results.Where(result => !result.IsCorrect || (result.IsAnswerable && !result.IsGrounded)).Select(result =>
            {
                var problem = !result.IsAnswerable ? "Should have been refused"
                    : !result.IsRetrieved ? "The search missed the answer"
                    : !result.IsCorrect ? "Wrong answer"
                    : "Right answer, wrong or missing citation";
                return $"**{result.Question.Question}** {problem}: \"{result.Reply.ReplaceLineEndings(" ").Trim()}\"";
            }),
        ];

    private static string Share(List<Result> results, Func<Result, bool> condition) =>
        $"{results.Count(condition)} of {results.Count}";

    private static string Times(IReadOnlyList<Result> results, Func<Result, TimeSpan> time)
    {
        var seconds = results.Select(result => time(result).TotalSeconds).Order().ToList();
        return string.Create(
            CultureInfo.InvariantCulture, $"{seconds[seconds.Count / 2]:0.#} seconds (median), {seconds[^1]:0.#} (longest)");
    }
}

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace AgenticAi.EvaluationTests;

internal static class EvaluationReport
{
    public static string Write(IReadOnlyList<Result> results, IReadOnlyDictionary<string, string> settings)
    {
        var answerable = results.Where(result => result.IsAnswerable).ToList();
        var unanswerable = results.Where(result => !result.IsAnswerable).ToList();
        var replies = answerable.Where(result => result.IsCorrect).ToList();
        var times = results.Select(result => result.Time.TotalSeconds).Order().ToList();

        var report = new StringBuilder($"""
            # Evaluation

            This page is written by the evaluation itself. It shows the last local run, good or bad.

            The [golden set](../tests/EvaluationTests/golden-set.json) has {answerable.Count} questions that the sample documents answer and {unanswerable.Count} that they don't. Every question goes through the running app.

            ## Result

            | Measure | Result |
            |---|---|
            | The search found a passage with the answer | {Share(answerable.Count(result => result.IsRetrieved), answerable.Count)} |
            | The answer was correct | {Share(replies.Count, answerable.Count)} |
            | The answer was correct and cited a passage that contains it | {Share(replies.Count(result => result.IsGrounded), answerable.Count)} |
            | Statements with a citation, in correct answers | {Share(replies.Sum(result => result.CitedStatements), replies.Sum(result => result.Statements))} |
            | Questions without an answer that were refused | {Share(unanswerable.Count(result => result.IsCorrect), unanswerable.Count)} |
            | Time for a whole reply | {times[times.Count / 2]:0} seconds (median), {times[^1]:0} seconds (longest) |

            These are simple text checks. They show whether the expected words appear, not how good the writing is.

            ## Settings

            | Setting | Value |
            |---|---|
            | Date | {DateTime.Now.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} |
            {string.Join('\n', settings.Select(setting => $"| {setting.Key} | {setting.Value} |"))}
            | Computer | {RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount} logical processors, models run without a GPU |

            """);

        var mistakes = results.Where(result => !result.IsCorrect || (result.IsAnswerable && !result.IsGrounded)).ToList();
        report.Append(CultureInfo.InvariantCulture, $"\n## What went wrong\n\n{(mistakes.Count == 0 ? "Nothing in this run.\n" : "")}");
        foreach (var result in mistakes)
        {
            var problem = !result.IsAnswerable ? "Should have been refused"
                : !result.IsRetrieved ? "The search missed the answer"
                : !result.IsCorrect ? "Wrong answer"
                : "Right answer, wrong or missing citation";
            report.Append(
                CultureInfo.InvariantCulture,
                $"- **{result.Question.Question}** {problem}: \"{result.Reply.ReplaceLineEndings(" ").Trim()}\"\n");
        }

        return report.ToString().ReplaceLineEndings("\n");
    }

    private static string Share(int part, int whole) => $"{part} of {whole}";
}

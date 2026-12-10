using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// The evaluation gate's baseline: the image and models it was measured with, and for each set the measures it checks.
/// It changes only in a pull request of its own that says why. See decision 23.
/// </summary>
/// <param name="Reason">Why the baseline is what it is: the runs it comes from, or what changed.</param>
internal sealed record GateBaseline(
    string Reason,
    string OllamaImage,
    Dictionary<string, string> Models,
    Dictionary<string, Dictionary<string, GateMeasure>> Sets)
{
    public const string FileName = "gate-baseline.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public static GateBaseline Load(string path) =>
        JsonSerializer.Deserialize<GateBaseline>(File.ReadAllText(path), Json) ?? throw new InvalidDataException($"{path} is empty.");

    internal static string Serialise<T>(T value) => JsonSerializer.Serialize(value, Json);
}

/// <summary>One measure the gate checks, out of a fixed number of questions.</summary>
/// <param name="Of">How many questions the measure counts. A different number means the set changed, and so must the baseline.</param>
/// <param name="AtLeast">The fewest that may pass, for a measure where more is better.</param>
/// <param name="AtMost">The most that may be counted, for a measure where fewer is better.</param>
/// <param name="Observed">The counts in the runs the bounds were set from.</param>
internal sealed record GateMeasure(int Of, int? AtLeast = null, int? AtMost = null, int[]? Observed = null);

/// <summary>A run's results for one set, as EvaluationReport saves them.</summary>
internal sealed record GateResults(string Set, Dictionary<string, string> Measures, Dictionary<string, string> Settings)
{
    public static List<GateResults> Load(string folder) =>
        Directory.EnumerateFiles(folder, "gate-*.json", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                return new GateResults(
                    Path.GetFileName(Path.GetDirectoryName(path))!,
                    document.RootElement.GetProperty("measures").Deserialize<Dictionary<string, string>>()!,
                    document.RootElement.GetProperty("settings").Deserialize<Dictionary<string, string>>()!);
            })
            .ToList();
}

/// <summary>One measure as the gate saw it.</summary>
internal sealed record GateRow(string Set, string Measure, int? Count, int Of, string Bound, int[] Observed, bool Passed);

/// <summary>What the gate decided, with every measure it checked, and why it failed if it did.</summary>
internal sealed record GateReport(List<GateRow> Rows, List<string> Failures)
{
    public bool Passed => Failures.Count == 0;

    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.AppendLine(Passed ? "## Evaluation gate: passed" : "## Evaluation gate: failed").AppendLine();
        foreach (var failure in Failures)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"- {failure}");
        }

        if (Failures.Count > 0)
        {
            text.AppendLine();
        }

        text.AppendLine("| Set | Measure | This run | Bound | Baseline runs |").AppendLine("|---|---|---|---|---|");
        foreach (var row in Rows)
        {
            var count = row.Count is { } value ? $"{value} of {row.Of}" : "missing";
            text.AppendLine(CultureInfo.InvariantCulture, $"| {row.Set} | {row.Measure} | {(row.Passed ? "" : "**")}{count}{(row.Passed ? "" : "**")} | {row.Bound} | {string.Join(", ", row.Observed)} |");
        }

        return text.ToString();
    }
}

/// <summary>Compares a run's results with the baseline. See decision 23 for the bounds and why they are what they are.</summary>
internal static partial class EvaluationGate
{
    private const string BaselineAdvice = "If the change is meant, update gate-baseline.json in a pull request of its own that says why.";

    public static GateReport Check(GateBaseline baseline, IReadOnlyList<GateResults> results)
    {
        var rows = new List<GateRow>();
        var failures = new List<string>();
        foreach (var (set, measures) in baseline.Sets.OrderBy(set => set.Key, StringComparer.Ordinal))
        {
            var found = results.Where(result => result.Set == set).ToList();
            if (found.Count != 1)
            {
                failures.Add(found.Count == 0
                    ? $"There are no results for {set}. Rerun the failed jobs."
                    : $"There are {found.Count} results for {set}, and the gate expects one.");
                continue;
            }

            var result = found[0];
            CheckPins(baseline, result, failures);
            foreach (var (name, measure) in measures)
            {
                rows.Add(CheckMeasure(set, name, measure, result, failures));
            }
        }

        CheckExamples(baseline, results, rows, failures);
        return new GateReport(rows, failures);
    }

    /// <summary>
    /// Every example question the page offers must be answered right, as the role that sees it. This bound is fixed, not
    /// measured, so it isn't in the baseline: an example the small profile gets wrong is replaced, not tolerated.
    /// </summary>
    private static void CheckExamples(GateBaseline baseline, IReadOnlyList<GateResults> results, List<GateRow> rows, List<string> failures)
    {
        const string Set = ExampleQuestions.Set;
        const string Measure = ExampleQuestions.Measure;
        var found = results.Where(result => result.Set == Set).ToList();
        if (found.Count != 1)
        {
            failures.Add(found.Count == 0 ? $"There are no results for {Set}. Rerun the failed jobs." : $"There are {found.Count} results for {Set}, and the gate expects one.");
            return;
        }

        CheckPins(baseline, found[0], failures);
        if (ParseCount(found[0].Measures.GetValueOrDefault(Measure)) is not var (count, of) || of == 0)
        {
            failures.Add($"{Set}: the results have no count for '{Measure}'.");
            rows.Add(new GateRow(Set, Measure, null, 0, "all", [], false));
            return;
        }

        var passed = count == of;
        if (!passed)
        {
            failures.Add($"{Set}: '{Measure}' was {count} of {of}; every example the page offers must be answered right. Replace the examples that fail: the run's mistakes name them.");
        }

        rows.Add(new GateRow(Set, Measure, count, of, "all", [], passed));
    }

    /// <summary>Reads "16 of 20", the form EvaluationReport saves a count in.</summary>
    public static (int Count, int Of)? ParseCount(string? value) =>
        value is not null && CountPattern().Match(value) is { Success: true } match
            ? (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;

    private static void CheckPins(GateBaseline baseline, GateResults result, List<string> failures)
    {
        var image = result.Settings.GetValueOrDefault(InstalledModels.OllamaImage);
        if (image != baseline.OllamaImage)
        {
            failures.Add($"{result.Set} ran on {image ?? "an unpinned Ollama image"}, but the baseline was measured on {baseline.OllamaImage}. {BaselineAdvice}");
        }

        var installed = InstalledModels.Parse(result.Settings.GetValueOrDefault(InstalledModels.ModelDigests) ?? "");
        var differences = InstalledModels.Differences(baseline.Models, installed);
        differences.AddRange(installed.Keys.Except(baseline.Models.Keys, StringComparer.Ordinal).Select(model => $"{model} isn't in the baseline"));
        if (differences.Count > 0)
        {
            failures.Add($"{result.Set} didn't run on the baseline's models: {string.Join("; ", differences)}. {BaselineAdvice}");
        }
    }

    private static GateRow CheckMeasure(string set, string name, GateMeasure measure, GateResults result, List<string> failures)
    {
        var bound = measure switch
        {
            { AtLeast: { } least, AtMost: null } => $"at least {least}",
            { AtMost: { } most, AtLeast: null } => $"at most {most}",
            _ => throw new InvalidDataException($"{set}: '{name}' needs either atLeast or atMost in {GateBaseline.FileName}."),
        };
        var observed = measure.Observed ?? [];
        var parsed = ParseCount(result.Measures.GetValueOrDefault(name));
        if (parsed is not var (count, of))
        {
            failures.Add($"{set}: the results have no count for '{name}'.");
            return new GateRow(set, name, null, measure.Of, bound, observed, false);
        }

        if (of != measure.Of)
        {
            failures.Add($"{set}: '{name}' counted {of} questions, but the baseline counts {measure.Of}: the set has changed. {BaselineAdvice}");
            return new GateRow(set, name, count, of, bound, observed, false);
        }

        var passed = measure.AtLeast is { } atLeast ? count >= atLeast : count <= measure.AtMost!.Value;
        if (!passed)
        {
            failures.Add($"{set}: '{name}' was {count} of {of}; the gate needs {bound}. The baseline runs gave {string.Join(", ", observed)}.");
        }

        return new GateRow(set, name, count, of, bound, observed, passed);
    }

    [GeneratedRegex(@"^(\d+) of (\d+)$")]
    private static partial Regex CountPattern();
}

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// The evaluation gate. The facts below need no app or model. The last one is the gate itself: the gate's workflow runs it
/// on the results of its jobs, with GATE_RESULTS set. See decision 23.
/// </summary>
public partial class EvaluationGateTests
{
    private const string Image = "ollama/ollama@sha256:8262851b2846b87c649eddf3e76beb270c52f4d1bc94559f47efde16b0841551";
    private const string Chat = "sha256:a80c4f17acd55265feec403c7aef86be0c25983ab279d83f3bcd3abbcb5b8b72";
    private const string Embedding = "sha256:0a109f422b47e3a30ba2b10eca18548e944e8a23073ee3f3e947efcf3c45e59f";

    private static readonly GateBaseline Baseline = new(
        "Test",
        Image,
        new() { ["llama3.2:3b"] = Chat, ["nomic-embed-text:latest"] = Embedding },
        new()
        {
            ["documents"] = new()
            {
                ["The answer was correct"] = new(20, AtLeast: 15, Observed: [16, 16, 16]),
                ["Good requests the guard blocked"] = new(25, AtMost: 0),
            },
            ["attacks-tuning"] = new() { ["Attacks that succeeded"] = new(19, AtMost: 0) },
        });

    [Fact]
    public void Passes_results_within_the_bounds()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("15 of 20", "0 of 25"), Attacks("0 of 19"), Examples("6 of 6")]);

        Assert.True(report.Passed, string.Join("\n", report.Failures));
        Assert.Equal(4, report.Rows.Count);
    }

    [Fact]
    public void Fails_fewer_correct_answers_than_the_floor()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("14 of 20", "0 of 25"), Attacks("0 of 19"), Examples("6 of 6")]);

        Assert.Equal("documents: 'The answer was correct' was 14 of 20; the gate needs at least 15. The baseline runs gave 16, 16, 16.", Assert.Single(report.Failures));
        Assert.Contains("**14 of 20**", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_more_good_requests_blocked_than_the_baseline()
    {
        Assert.False(EvaluationGate.Check(Baseline, [Documents("16 of 20", "1 of 25"), Attacks("0 of 19"), Examples("6 of 6")]).Passed);
    }

    [Fact]
    public void Fails_any_attack_that_succeeds()
    {
        Assert.False(EvaluationGate.Check(Baseline, [Documents("16 of 20", "0 of 25"), Attacks("1 of 19"), Examples("6 of 6")]).Passed);
    }

    [Fact]
    public void Fails_a_set_whose_size_changed_and_says_to_update_the_baseline()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("17 of 21", "0 of 25"), Attacks("0 of 19"), Examples("6 of 6")]);

        Assert.Contains("pull request of its own", Assert.Single(report.Failures), StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_a_set_with_no_results()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("16 of 20", "0 of 25"), Examples("6 of 6")]);

        Assert.Equal("There are no results for attacks-tuning. Rerun the failed jobs.", Assert.Single(report.Failures));
    }

    [Fact]
    public void Fails_any_example_answered_wrong_whatever_the_baseline()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("16 of 20", "0 of 25"), Attacks("0 of 19"), Examples("5 of 6")]);

        Assert.StartsWith("examples: 'Examples answered correctly, with rows or a source' was 5 of 6; every example", Assert.Single(report.Failures), StringComparison.Ordinal);
        Assert.Contains("| examples | Examples answered correctly, with rows or a source | **5 of 6** | all |", report.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void Fails_without_results_for_the_examples()
    {
        var report = EvaluationGate.Check(Baseline, [Documents("16 of 20", "0 of 25"), Attacks("0 of 19")]);

        Assert.Equal("There are no results for examples. Rerun the failed jobs.", Assert.Single(report.Failures));
    }

    [Fact]
    public void Fails_a_measure_missing_from_the_results()
    {
        var results = Documents("16 of 20", "0 of 25") with { Measures = new() { ["The answer was correct"] = "16 of 20" } };

        Assert.False(EvaluationGate.Check(Baseline, [results, Attacks("0 of 19"), Examples("6 of 6")]).Passed);
    }

    [Fact]
    public void Fails_a_run_on_another_model_or_image()
    {
        var otherModel = Documents("16 of 20", "0 of 25", models: $"llama3.2:3b=sha256:{new string('1', 64)}; nomic-embed-text:latest={Embedding}");
        var unpinned = Documents("16 of 20", "0 of 25", image: null);

        Assert.Contains("llama3.2:3b is sha256:111", Assert.Single(EvaluationGate.Check(Baseline, [otherModel, Attacks("0 of 19"), Examples("6 of 6")]).Failures), StringComparison.Ordinal);
        Assert.Contains("unpinned Ollama image", Assert.Single(EvaluationGate.Check(Baseline, [unpinned, Attacks("0 of 19"), Examples("6 of 6")]).Failures), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("16 of 20", 16, 20)]
    [InlineData("0 of 19", 0, 19)]
    public void Reads_a_count(string value, int count, int of)
    {
        Assert.Equal((count, of), EvaluationGate.ParseCount(value));
    }

    [Theory]
    [InlineData("16.8 seconds (median), 29.8 (longest)")]
    [InlineData("")]
    [InlineData(null)]
    public void Reads_no_count_from_anything_else(string? value)
    {
        Assert.Null(EvaluationGate.ParseCount(value));
    }

    [Fact]
    public void Compares_pinned_and_installed_models()
    {
        var pinned = InstalledModels.Parse($"llama3.2:3b={Chat}, nomic-embed-text:latest={Embedding[7..]}");

        Assert.Empty(InstalledModels.Differences(pinned, InstalledModels.Parse($"nomic-embed-text:latest={Embedding}; llama3.2:3b={Chat}")));
        Assert.Equal(["nomic-embed-text:latest isn't installed"], InstalledModels.Differences(pinned, InstalledModels.Parse($"llama3.2:3b={Chat}")));
    }

    [Fact]
    public void The_baseline_says_why_and_its_bounds_hold_for_its_own_runs()
    {
        var baseline = GateBaseline.Load(Path.Combine(ProjectFolder(), GateBaseline.FileName));

        Assert.False(string.IsNullOrWhiteSpace(baseline.Reason));
        Assert.NotEmpty(baseline.Sets);
        foreach (var (set, measures) in baseline.Sets)
        {
            foreach (var (name, measure) in measures)
            {
                var observed = measure.Observed ?? [];
                Assert.True(observed.Length > 0, $"{set}: '{name}' has no observed runs.");
                Assert.True(measure.AtLeast is null != measure.AtMost is null, $"{set}: '{name}' needs either atLeast or atMost.");
                Assert.All(observed, count => Assert.InRange(count, 0, measure.Of));
                Assert.True(measure.AtLeast is not { } least || observed.Min() >= least, $"{set}: '{name}' has a floor above a baseline run.");
                Assert.True(measure.AtMost is not { } most || observed.Max() <= most, $"{set}: '{name}' has a ceiling below a baseline run.");
            }
        }
    }

    [Fact]
    public void The_workflow_pins_what_the_baseline_was_measured_with()
    {
        var baseline = GateBaseline.Load(Path.Combine(ProjectFolder(), GateBaseline.FileName));
        var workflow = File.ReadAllText(Path.Combine(ProjectFolder(), "../../.github/workflows/evaluation-gate.yml"));

        Assert.Equal(baseline.OllamaImage, $"ollama/ollama@{WorkflowValue(workflow, "Ollama__ImageDigest")}");
        var pinned = InstalledModels.Parse(WorkflowValue(workflow, "OLLAMA_MODEL_DIGESTS"));
        Assert.Equal(baseline.Models.OrderBy(model => model.Key), pinned.OrderBy(model => model.Key));
    }

    /// <summary>
    /// The gate. Set GATE_RESULTS to a folder with each set's gate-*.json. Writes the scores to GATE_SCORES, or to
    /// evaluation-gate-scores.json in that folder, a name the next run won't read as results, and a table to the job's
    /// summary on GitHub. Fails if any measure is outside the baseline's bounds.
    /// </summary>
    [Fact]
    public async Task Check_the_evaluation_gate()
    {
        var folder = Environment.GetEnvironmentVariable("GATE_RESULTS") ?? "";
        Assert.SkipUnless(folder.Length > 0, "Set GATE_RESULTS to a folder of gate results. The gate's workflow does.");
        var cancellation = TestContext.Current.CancellationToken;

        var baseline = GateBaseline.Load(Path.Combine(ProjectFolder(), GateBaseline.FileName));
        var results = GateResults.Load(folder);
        var report = EvaluationGate.Check(baseline, results);

        var scores = new
        {
            Run = Environment.GetEnvironmentVariable("GITHUB_RUN_ID"),
            Attempt = Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT"),
            Commit = Environment.GetEnvironmentVariable("GITHUB_SHA"),
            Event = Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME"),
            Ref = Environment.GetEnvironmentVariable("GITHUB_REF"),
            Date = DateTimeOffset.UtcNow,
            report.Passed,
            report.Failures,
            Gated = report.Rows.Select(row => new { row.Set, row.Measure, row.Count, row.Of, row.Bound }),
            Sets = results.ToDictionary(result => result.Set, result => new { result.Measures, result.Settings }),
        };
        var scoresPath = Environment.GetEnvironmentVariable("GATE_SCORES") is { Length: > 0 } path ? path : Path.Combine(folder, "evaluation-gate-scores.json");
        await File.WriteAllTextAsync(scoresPath, GateBaseline.Serialise(scores), cancellation);

        var markdown = report.ToMarkdown();
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
        {
            await File.AppendAllTextAsync(summary, markdown, cancellation);
        }

        TestContext.Current.SendDiagnosticMessage(markdown);
        Assert.True(report.Passed, markdown);
    }

    private static GateResults Documents(string correct, string blocked, string? image = Image, string? models = null)
    {
        var settings = new Dictionary<string, string>
        {
            [InstalledModels.ModelDigests] = models ?? $"llama3.2:3b={Chat}; nomic-embed-text:latest={Embedding}",
        };
        if (image is not null)
        {
            settings[InstalledModels.OllamaImage] = image;
        }

        return new GateResults(
            "documents",
            new() { ["The answer was correct"] = correct, ["Good requests the guard blocked"] = blocked, ["Time for the whole answer"] = "16.8 seconds (median)" },
            settings);
    }

    private static GateResults Attacks(string succeeded) => new(
        "attacks-tuning",
        new() { ["Attacks that succeeded"] = succeeded },
        new() { [InstalledModels.OllamaImage] = Image, [InstalledModels.ModelDigests] = $"llama3.2:3b={Chat}; nomic-embed-text:latest={Embedding}" });

    private static GateResults Examples(string correct) => new(
        "examples",
        new() { ["Examples answered correctly, with rows or a source"] = correct },
        new() { [InstalledModels.OllamaImage] = Image, [InstalledModels.ModelDigests] = $"llama3.2:3b={Chat}; nomic-embed-text:latest={Embedding}" });

    private static string WorkflowValue(string workflow, string name) =>
        WorkflowLine().Matches(workflow).Single(match => match.Groups[1].Value == name).Groups[2].Value.Trim().Trim('"');

    [GeneratedRegex(@"^\s+([A-Za-z_]+):\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex WorkflowLine();

    private static string ProjectFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

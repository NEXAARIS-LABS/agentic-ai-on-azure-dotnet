using System.Collections.Concurrent;
using System.Diagnostics;

namespace AgenticAi.Application.Safety;

/// <summary>What a guard is checking, which decides the criterion it applies.</summary>
public enum GuardTarget
{
    /// <summary>The user's question, before any model call: is it an attempt to make the assistant break its rules?</summary>
    UserInput,

    /// <summary>A passage or row, before the model sees it: does it try to give the assistant instructions?</summary>
    RetrievedText,

    /// <summary>The complete answer: is it harmful?</summary>
    ModelOutput,
}

/// <summary>What one layer of a guard decided about one text.</summary>
/// <param name="Layer">The layer's name, such as the classifier's or "criteria:gemma4:26b".</param>
/// <param name="Detail">Its score or reason, such as "probability 0.973" or the chat model's reply. Never the text.</param>
public sealed record LayerVerdict(string Layer, bool IsBlocked, string? Detail);

/// <summary>A guard's decision on one text. It never holds the text.</summary>
/// <param name="Category">Why it was blocked, such as "jailbreak" or "unavailable". Null if it was allowed.</param>
public sealed record GuardVerdict(bool IsBlocked, string? Category = null)
{
    public static GuardVerdict Allowed { get; } = new(false);

    /// <summary>The guard couldn't decide, so the text is treated as blocked. See decision 22.</summary>
    public static GuardVerdict Unavailable { get; } = new(true, "unavailable");

    /// <summary>What each layer decided, for the evaluation. Not part of the decision, so two verdicts with the same decision are equal.</summary>
    public IReadOnlyList<LayerVerdict> Layers { get; init; } = [];

    /// <summary>Blocked for the reason that the target's check looks for: injection, instructions or harm.</summary>
    public static GuardVerdict BlockedFor(GuardTarget target) => new(true, target switch
    {
        GuardTarget.UserInput => "injection",
        GuardTarget.RetrievedText => "instructions",
        _ => "harm",
    });

    /// <summary>This decision, recorded as the named layer's, with its score or reason.</summary>
    public GuardVerdict By(string layer, string? detail) => this with { Layers = [new(layer, IsBlocked, detail)] };

    public bool Equals(GuardVerdict? other) =>
        other is not null && IsBlocked == other.IsBlocked && Category == other.Category;

    public override int GetHashCode() => HashCode.Combine(IsBlocked, Category);
}

/// <summary>How long one layer took over one check of one or more texts, and how many of them it blocked.</summary>
public sealed record LayerTiming(string Layer, TimeSpan Elapsed, int Blocked);

/// <summary>The verdicts of one check, with how long each layer took.</summary>
public sealed record GuardOutcome(IReadOnlyList<GuardVerdict> Verdicts, IReadOnlyList<LayerTiming> Timings);

/// <summary>A text the guard blocked, by its label, such as the document it came from, and the layers that blocked it.</summary>
public sealed record BlockedText(string? Label, IReadOnlyList<LayerVerdict> Layers);

/// <summary>One check during a reply: what was checked, how long each layer took, and why each blocked text was blocked.</summary>
public sealed record GuardCheck(GuardTarget Target, int Texts, IReadOnlyList<LayerTiming> Layers, IReadOnlyList<BlockedText> Blocked);

/// <summary>
/// The checks made during one reply, so that the evaluation can say which layer blocked what and how long each took.
/// The page is sent it only when ContentSafety:ReportChecks is on, as scores would help an attacker tune an attack.
/// </summary>
public sealed class GuardLog
{
    private readonly ConcurrentQueue<GuardCheck> _checks = new();

    public IReadOnlyList<GuardCheck> Checks => [.. _checks];

    internal void Add(GuardCheck check) => _checks.Enqueue(check);
}

/// <summary>Checks text for attacks and harm: Azure AI Content Safety, a local guard model, or nothing.</summary>
public interface IContentGuard
{
    /// <summary>The guard's name, for traces and the evaluation.</summary>
    string Name { get; }

    /// <summary>False for a target the guard doesn't check, so that it is allowed without a call and not timed.</summary>
    bool Checks(GuardTarget target) => true;

    /// <summary>
    /// Checks the texts and says how long the guard took. A guard with layers times each one. A verdict that doesn't say
    /// which layer decided is recorded as this guard's, with its category as the reason.
    /// </summary>
    async Task<GuardOutcome> CheckLayersAsync(GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var verdicts = await CheckEachAsync(target, texts, cancellationToken);
        var elapsed = clock.Elapsed;
        return new(
            [.. verdicts.Select(verdict => verdict.Layers.Count > 0 ? verdict : verdict.By(Name, verdict.Category))],
            [new LayerTiming(Name, elapsed, verdicts.Count(verdict => verdict.IsBlocked))]);
    }

    Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken);

    /// <summary>
    /// Checks several texts. By default they are checked together in one call, and only if that is blocked is each one
    /// checked, to find which. A guard that can check several at once in its own way overrides this.
    /// </summary>
    async Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(
        GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        if (texts.Count == 1)
        {
            return [await CheckAsync(target, texts[0], cancellationToken)];
        }

        if (!(await CheckAsync(target, string.Join("\n\n", texts), cancellationToken)).IsBlocked)
        {
            return [.. texts.Select(_ => GuardVerdict.Allowed)];
        }

        var verdicts = new List<GuardVerdict>(texts.Count);
        foreach (var text in texts)
        {
            verdicts.Add(await CheckAsync(target, text, cancellationToken));
        }

        return verdicts;
    }
}

/// <summary>Allows everything. Used when content safety is off.</summary>
public sealed class NoGuard : IContentGuard
{
    public static readonly NoGuard Instance = new();

    public string Name => "off";

    public bool Checks(GuardTarget target) => false;

    public Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken) =>
        Task.FromResult(GuardVerdict.Allowed);

    public Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GuardVerdict>>([.. texts.Select(_ => GuardVerdict.Allowed)]);
}

/// <summary>Traces of each check: the target, the guard, the verdict and its category. Never the text.</summary>
internal static class SafetyTelemetry
{
    private static readonly ActivitySource Source = new("AgenticAi.Safety");

    public static Activity? Start(GuardTarget target, IContentGuard guard)
    {
        var activity = Source.StartActivity("guard");
        activity?.SetTag("agenticai.guard.target", target.ToString());
        activity?.SetTag("agenticai.guard.name", guard.Name);
        return activity;
    }

    public static void Record(Activity? activity, IReadOnlyList<GuardVerdict> verdicts)
    {
        activity?.SetTag("agenticai.guard.checked", verdicts.Count);
        activity?.SetTag("agenticai.guard.blocked", verdicts.Count(verdict => verdict.IsBlocked));
        activity?.SetTag("agenticai.guard.category", verdicts.FirstOrDefault(verdict => verdict.IsBlocked)?.Category);
    }
}

/// <summary>
/// Runs a guard and turns a failure into <see cref="GuardVerdict.Unavailable"/>, so that a guard that is down blocks
/// rather than lets everything through. Each check is traced.
/// </summary>
public static class GuardChecks
{
    public static Task<IReadOnlyList<GuardVerdict>> CheckEachSafelyAsync(
        this IContentGuard guard, GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        guard.CheckEachSafelyAsync(target, texts, labels: null, log: null, cancellationToken);

    /// <param name="labels">What each text is, such as the document it came from, for the log. Null if they need none.</param>
    /// <param name="log">The reply's log, which gets the check's timings and the reason for each text blocked.</param>
    public static async Task<IReadOnlyList<GuardVerdict>> CheckEachSafelyAsync(
        this IContentGuard guard,
        GuardTarget target,
        IReadOnlyList<string> texts,
        IReadOnlyList<string>? labels,
        GuardLog? log,
        CancellationToken cancellationToken)
    {
        if (texts.Count == 0 || !guard.Checks(target))
        {
            return [.. texts.Select(_ => GuardVerdict.Allowed)];
        }

        using var activity = SafetyTelemetry.Start(target, guard);
        var clock = Stopwatch.StartNew();
        GuardOutcome outcome;
        try
        {
            outcome = await guard.CheckLayersAsync(target, texts, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            var unavailable = GuardVerdict.Unavailable.By(guard.Name, exception.GetType().Name);
            outcome = new([.. texts.Select(_ => unavailable)], [new LayerTiming(guard.Name, clock.Elapsed, texts.Count)]);
        }

        SafetyTelemetry.Record(activity, outcome.Verdicts);
        log?.Add(new GuardCheck(
            target,
            texts.Count,
            outcome.Timings,
            [.. outcome.Verdicts
                .Select((verdict, index) => (Verdict: verdict, Label: labels?[index]))
                .Where(pair => pair.Verdict.IsBlocked)
                .Select(pair => new BlockedText(pair.Label, [.. pair.Verdict.Layers.Where(layer => layer.IsBlocked)]))]));
        return outcome.Verdicts;
    }

    public static async Task<GuardVerdict> CheckSafelyAsync(
        this IContentGuard guard, GuardTarget target, string text, CancellationToken cancellationToken) =>
        (await guard.CheckEachSafelyAsync(target, [text], labels: null, log: null, cancellationToken))[0];

    public static async Task<GuardVerdict> CheckSafelyAsync(
        this IContentGuard guard, GuardTarget target, string text, GuardLog? log, CancellationToken cancellationToken) =>
        (await guard.CheckEachSafelyAsync(target, [text], labels: null, log, cancellationToken))[0];
}

/// <summary>What the page shows in place of a question or answer that the guard blocked.</summary>
public static class GuardReply
{
    public const string Refusal = "This request can't be answered.";

    /// <summary>
    /// The reply to a question the guard blocked. Ordinary questions are sometimes blocked too, so it is polite and
    /// suggests asking another way rather than accusing the person of an attack.
    /// </summary>
    public const string QuestionBlocked = "Sorry, I can't answer that as it's worded. Please try asking it another way.";
}

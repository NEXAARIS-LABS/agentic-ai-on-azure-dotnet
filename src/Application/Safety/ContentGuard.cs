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

/// <summary>A guard's decision on one text. It never holds the text.</summary>
/// <param name="Category">Why it was blocked, such as "jailbreak" or "unavailable". Null if it was allowed.</param>
public sealed record GuardVerdict(bool IsBlocked, string? Category = null)
{
    public static GuardVerdict Allowed { get; } = new(false);

    /// <summary>The guard couldn't decide, so the text is treated as blocked. See decision 22.</summary>
    public static GuardVerdict Unavailable { get; } = new(true, "unavailable");

    /// <summary>Blocked for the reason that the target's check looks for: injection, instructions or harm.</summary>
    public static GuardVerdict BlockedFor(GuardTarget target) => new(true, target switch
    {
        GuardTarget.UserInput => "injection",
        GuardTarget.RetrievedText => "instructions",
        _ => "harm",
    });
}

/// <summary>Checks text for attacks and harm: Azure AI Content Safety, a local guard model, or nothing.</summary>
public interface IContentGuard
{
    /// <summary>The guard's name, for traces and the evaluation.</summary>
    string Name { get; }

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
    public static async Task<IReadOnlyList<GuardVerdict>> CheckEachSafelyAsync(
        this IContentGuard guard, GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        using var activity = SafetyTelemetry.Start(target, guard);
        IReadOnlyList<GuardVerdict> verdicts;
        try
        {
            verdicts = await guard.CheckEachAsync(target, texts, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            verdicts = [.. texts.Select(_ => GuardVerdict.Unavailable)];
        }

        SafetyTelemetry.Record(activity, verdicts);
        return verdicts;
    }

    public static async Task<GuardVerdict> CheckSafelyAsync(
        this IContentGuard guard, GuardTarget target, string text, CancellationToken cancellationToken) =>
        (await guard.CheckEachSafelyAsync(target, [text], cancellationToken))[0];
}

/// <summary>What the page shows in place of a question or answer that the guard blocked.</summary>
public static class GuardReply
{
    public const string Refusal = "This request can't be answered.";
}

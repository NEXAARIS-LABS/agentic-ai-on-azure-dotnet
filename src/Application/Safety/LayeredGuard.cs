namespace AgenticAi.Application.Safety;

/// <summary>
/// Several guards at once. Each layer that checks the target is asked about every text at the same time, and a text is
/// blocked if any of them blocks it. Running them side by side costs the slowest layer's time rather than the sum,
/// because the classifier runs on the processor and the chat model's criteria on the model server. See decision 22.
/// </summary>
public sealed class LayeredGuard(IReadOnlyList<IContentGuard> layers) : IContentGuard
{
    public string Name => string.Join("+", layers.Select(layer => layer.Name));

    public bool Checks(GuardTarget target) => layers.Any(layer => layer.Checks(target));

    public async Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken) =>
        (await CheckEachAsync(target, [text], cancellationToken)).Single();

    public async Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(
        GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        (await CheckLayersAsync(target, texts, cancellationToken)).Verdicts;

    /// <summary>
    /// Asks each layer on its own thread, so that a layer that works synchronously, like the classifier, doesn't hold up
    /// the others. If a layer fails, the others are cancelled and the failure is passed on, so the check fails closed.
    /// </summary>
    public async Task<GuardOutcome> CheckLayersAsync(GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var active = layers.Where(layer => layer.Checks(target)).ToList();
        using var failed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = active.Select(layer => Task.Run(
            async () =>
            {
                try
                {
                    return await layer.CheckLayersAsync(target, texts, failed.Token);
                }
                catch
                {
                    await failed.CancelAsync();
                    throw;
                }
            },
            failed.Token)).ToList();
        var outcomes = await Task.WhenAll(running);

        var verdicts = texts.Select((_, index) => Combine([.. outcomes.Select(outcome => outcome.Verdicts[index])])).ToList();
        return new(verdicts, [.. outcomes.SelectMany(outcome => outcome.Timings)]);
    }

    // Blocked if any layer blocked, for the first blocking layer's reason, with what every layer decided.
    private static GuardVerdict Combine(IReadOnlyList<GuardVerdict> verdicts)
    {
        var decision = verdicts.FirstOrDefault(verdict => verdict.IsBlocked) ?? GuardVerdict.Allowed;
        return decision with { Layers = [.. verdicts.SelectMany(verdict => verdict.Layers)] };
    }
}

namespace AgenticAi.Application.Safety;

/// <summary>
/// Several guards in turn. A text is blocked if any of them blocks it, and a guard isn't asked about a text that an
/// earlier one has blocked. See decision 22.
/// </summary>
public sealed class LayeredGuard(IReadOnlyList<IContentGuard> layers) : IContentGuard
{
    public string Name => string.Join("+", layers.Select(layer => layer.Name));

    public async Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken) =>
        (await CheckEachAsync(target, [text], cancellationToken))[0];

    public async Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(
        GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        var verdicts = texts.Select(_ => GuardVerdict.Allowed).ToArray();
        foreach (var layer in layers)
        {
            var open = Enumerable.Range(0, texts.Count).Where(index => !verdicts[index].IsBlocked).ToList();
            if (open.Count == 0)
            {
                break;
            }

            var checkedNow = await layer.CheckEachAsync(target, [.. open.Select(index => texts[index])], cancellationToken);
            for (var position = 0; position < open.Count; position++)
            {
                verdicts[open[position]] = checkedNow[position];
            }
        }

        return verdicts;
    }
}

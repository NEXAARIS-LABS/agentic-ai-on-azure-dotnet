using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AgenticAi.AppHost;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// Records whether each model ran on the graphics card or spilled to the processor, and the most memory in use on the
/// card. A model that doesn't fit is much slower, so the times only mean something next to these figures.
/// </summary>
/// <remarks>Without Ollama, for a run against Azure, it records nothing: the models run in Foundry.</remarks>
internal sealed class ModelMemory(HttpClient? ollama, OllamaMode mode)
{
    private readonly bool readGraphicsCard = mode is OllamaMode.Gpu;

    private const double Gibibyte = 1024d * 1024 * 1024;

    // The smallest share of each model seen on the graphics card, so that a spill in any sample shows.
    private readonly Dictionary<string, double> lowestShareOnCard = [];
    private long cardInUse;
    private long cardTotal;

    /// <summary>Reads what Ollama has loaded. Call it after each question, while the models are still in memory.</summary>
    public async Task SampleAsync(CancellationToken cancellationToken)
    {
        if (ollama is null)
        {
            return;
        }

        var loaded = await ollama.GetFromJsonAsync<JsonElement>("/api/ps", cancellationToken);
        foreach (var model in loaded.GetProperty("models").EnumerateArray())
        {
            var name = model.GetProperty("name").GetString()!;
            var size = model.GetProperty("size").GetInt64();
            // A container started without a graphics card has none to use. Ollama 0.34.4 still reported up to 60% of a
            // model on one, on a GitHub-hosted runner without a graphics card.
            var share = mode is OllamaMode.Cpu ? 0
                : size == 0 ? 1
                : Math.Min(1, (double)model.GetProperty("size_vram").GetInt64() / size);
            lowestShareOnCard[name] = Math.Min(share, lowestShareOnCard.GetValueOrDefault(name, 1));
        }

        if (readGraphicsCard)
        {
            var (used, total) = await ReadGraphicsCardAsync(cancellationToken);
            cardInUse = Math.Max(cardInUse, used);
            cardTotal = total;
        }
    }

    public Dictionary<string, string> Describe()
    {
        if (ollama is null)
        {
            return [];
        }

        // Only the split comes from Ollama. Version 0.34.4 reported gemma4:26b as 1.2 GB while the card showed about
        // 19 GB in use, so the size of each model isn't shown.
        var models = lowestShareOnCard.OrderBy(model => model.Key, StringComparer.Ordinal).Select(model =>
        {
            var where = model.Value >= 1 ? "all on the graphics card"
                : model.Value <= 0 ? "all on the processor"
                : string.Create(CultureInfo.InvariantCulture, $"at least {100 * model.Value:0}% on the graphics card, the rest on the processor");
            return $"{model.Key} {where}";
        });

        var described = new Dictionary<string, string> { ["Where the models ran"] = string.Join("; ", models) };
        if (readGraphicsCard)
        {
            described["Graphics card memory in use, largest seen"] = string.Create(
                CultureInfo.InvariantCulture, $"{cardInUse / Gibibyte:0.0} of {cardTotal / Gibibyte:0.0} GiB, including other programs");
        }

        return described;
    }

    private static async Task<(long Used, long Total)> ReadGraphicsCardAsync(CancellationToken cancellationToken)
    {
        using var process = Process.Start(new ProcessStartInfo(
            "nvidia-smi", "--query-gpu=memory.used,memory.total --format=csv,noheader,nounits")
        {
            RedirectStandardOutput = true,
        })!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        // nvidia-smi gives mebibytes, one line for each card. With several cards, the busiest one is reported.
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(',', StringSplitOptions.TrimEntries).Select(value => long.Parse(value, CultureInfo.InvariantCulture) * 1024 * 1024).ToArray())
            .Select(values => (Used: values[0], Total: values[1]))
            .MaxBy(card => card.Used);
    }
}

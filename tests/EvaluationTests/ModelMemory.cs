using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// Records whether each model ran on the graphics card or spilled to the processor, and the most memory in use on the
/// card. A model that doesn't fit is much slower, so the times only mean something next to these figures.
/// </summary>
internal sealed class ModelMemory(HttpClient ollama, bool readGraphicsCard)
{
    private const double Gibibyte = 1024d * 1024 * 1024;

    private readonly Dictionary<string, (long Size, long OnGraphicsCard)> largest = [];
    private long cardInUse;
    private long cardTotal;

    /// <summary>Reads what Ollama has loaded. Call it after each question, while the models are still in memory.</summary>
    public async Task SampleAsync(CancellationToken cancellationToken)
    {
        var loaded = await ollama.GetFromJsonAsync<JsonElement>("/api/ps", cancellationToken);
        foreach (var model in loaded.GetProperty("models").EnumerateArray())
        {
            var name = model.GetProperty("name").GetString()!;
            var size = model.GetProperty("size").GetInt64();
            if (!largest.TryGetValue(name, out var seen) || size > seen.Size)
            {
                largest[name] = (size, model.GetProperty("size_vram").GetInt64());
            }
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
        // Only the split comes from Ollama. Version 0.34.4 reported gemma4:26b as 1.2 GB while the card showed about
        // 19 GB in use, so the size of each model isn't shown.
        var models = largest.OrderBy(model => model.Key, StringComparer.Ordinal).Select(model =>
        {
            var (size, onCard) = model.Value;
            var where = onCard >= size ? "all on the graphics card"
                : onCard == 0 ? "all on the processor"
                : string.Create(CultureInfo.InvariantCulture, $"{100d * onCard / size:0}% on the graphics card, the rest on the processor");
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

        // nvidia-smi gives mebibytes.
        var values = output.Split(',', StringSplitOptions.TrimEntries).Select(value => long.Parse(value, CultureInfo.InvariantCulture) * 1024 * 1024).ToArray();
        return (values[0], values[1]);
    }
}

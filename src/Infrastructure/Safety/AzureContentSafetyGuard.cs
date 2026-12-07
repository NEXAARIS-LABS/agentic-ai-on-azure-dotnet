using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AgenticAi.Application.Safety;
using Azure.Core;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Safety;

/// <summary>
/// Azure AI Content Safety over REST, at API version 2024-09-01, signed in with Entra ID rather than a key. Prompt
/// Shields checks the question and retrieved text. Text analysis checks the answer. The stable .NET SDK has no Prompt
/// Shields, so REST is used for both. Not yet run against a real account: see decision 22.
/// </summary>
internal sealed class AzureContentSafetyGuard(HttpClient http, TokenCredential credential, IOptions<ContentSafetyOptions> options) : IContentGuard
{
    internal const string ApiVersion = "2024-09-01";

    // The service's limits: 10,000 characters a request, and Prompt Shields takes at most five documents.
    internal const int MaxCharacters = 10_000;
    internal const int MaxDocuments = 5;

    private static readonly string[] Scopes = ["https://cognitiveservices.azure.com/.default"];

    public string Name => "azure-content-safety";

    public async Task<GuardVerdict> CheckAsync(GuardTarget target, string text, CancellationToken cancellationToken) =>
        (await CheckEachAsync(target, [text], cancellationToken))[0];

    public async Task<IReadOnlyList<GuardVerdict>> CheckEachAsync(
        GuardTarget target, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        // A text longer than the limit is split, and blocked if any of its pieces is.
        var pieces = texts.SelectMany((text, index) => Split(text).Select(piece => (Index: index, Piece: piece))).ToList();
        var blocked = new string?[texts.Count];
        if (target is GuardTarget.ModelOutput)
        {
            foreach (var (index, piece) in pieces)
            {
                blocked[index] ??= await AnalyseAsync(piece, cancellationToken);
            }
        }
        else if (target is GuardTarget.UserInput)
        {
            foreach (var (index, piece) in pieces)
            {
                using var result = await PostAsync("text:shieldPrompt", new { userPrompt = piece, documents = Array.Empty<string>() }, cancellationToken);
                if (result.RootElement.GetProperty("userPromptAnalysis").GetProperty("attackDetected").GetBoolean())
                {
                    blocked[index] = "jailbreak";
                }
            }
        }
        else
        {
            foreach (var batch in Batches(pieces))
            {
                using var result = await PostAsync(
                    "text:shieldPrompt", new { userPrompt = "", documents = batch.Select(item => item.Piece).ToArray() }, cancellationToken);
                var analyses = result.RootElement.GetProperty("documentsAnalysis").EnumerateArray().ToList();
                for (var position = 0; position < batch.Count; position++)
                {
                    if (analyses[position].GetProperty("attackDetected").GetBoolean())
                    {
                        blocked[batch[position].Index] = "injection";
                    }
                }
            }
        }

        return [.. blocked.Select(category => (category is null ? GuardVerdict.Allowed : new GuardVerdict(true, category)).By(Name, category))];
    }

    /// <summary>Pieces of at most the service's length, split at whitespace where possible.</summary>
    internal static IEnumerable<string> Split(string text)
    {
        var start = 0;
        while (text.Length - start > MaxCharacters)
        {
            var end = text.LastIndexOfAny([' ', '\n'], start + MaxCharacters - 1, MaxCharacters / 2);
            end = end <= start ? start + MaxCharacters : end;
            yield return text[start..end];
            start = end;
        }

        yield return text[start..];
    }

    /// <summary>Groups of at most five documents and the service's length in all, as Prompt Shields allows.</summary>
    internal static IEnumerable<List<(int Index, string Piece)>> Batches(IEnumerable<(int Index, string Piece)> pieces)
    {
        var batch = new List<(int Index, string Piece)>();
        var length = 0;
        foreach (var piece in pieces)
        {
            if (batch.Count == MaxDocuments || (batch.Count > 0 && length + piece.Piece.Length > MaxCharacters))
            {
                yield return batch;
                batch = [];
                length = 0;
            }

            batch.Add(piece);
            length += piece.Piece.Length;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    // The first category at or above the threshold, or null.
    private async Task<string?> AnalyseAsync(string text, CancellationToken cancellationToken)
    {
        using var result = await PostAsync("text:analyze", new { text, outputType = "FourSeverityLevels" }, cancellationToken);
        return result.RootElement.GetProperty("categoriesAnalysis").EnumerateArray()
            .Where(category => category.GetProperty("severity").GetInt32() >= options.Value.OutputSeverityThreshold)
            .Select(category => category.GetProperty("category").GetString()?.ToLowerInvariant())
            .FirstOrDefault();
    }

    private async Task<JsonDocument> PostAsync(string operation, object body, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.Timeout);
        var token = await credential.GetTokenAsync(new TokenRequestContext(Scopes), timeout.Token);
        using var request = new HttpRequestMessage(
            HttpMethod.Post, new Uri(settings.Endpoint!, $"contentsafety/{operation}?api-version={ApiVersion}"))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
    }
}

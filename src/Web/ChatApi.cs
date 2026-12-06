using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgenticAi.Web;

/// <summary>A passage from a document, or the rows from a data tool, that a reply can cite.</summary>
public sealed record Citation(int Number, string Source, string? Section, int? Page, string Text);

/// <summary>Part of a reply, and whether a quote from a source supports it. Support is a name, such as "QuoteVerified".</summary>
public sealed record Statement(string Text, string Support, int? Source, string? Quote);

/// <summary>A tool the model called. RowCount is null if the call failed. Agent is null on the single-agent path.</summary>
public sealed record ToolCall(
    string Name, IReadOnlyDictionary<string, JsonElement> Arguments, int? RowCount, IReadOnlyList<Citation> Sources, string? Agent = null);

/// <summary>What an agent did, such as planning or looking something up.</summary>
public sealed record AgentStep(string Agent, string Action, string Status, string? Detail);

/// <summary>The verifier's view of one statement. Kind is a name, such as "Supported" or "WrongFigure".</summary>
public sealed record Verdict(int Statement, string Text, string Kind);

public sealed record VerifierVerdict(bool Checked, bool Flagged, int Attempts, IReadOnlyList<Verdict> Verdicts);

public sealed record AgentUsage(string Agent, int Calls, long InputTokens, long OutputTokens);

internal sealed record ChatMessage(
    string Speaker,
    string Text,
    IReadOnlyList<Citation> Sources,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<ToolCall> Tools,
    IReadOnlyList<string> Notices,
    IReadOnlyList<AgentStep> Steps,
    VerifierVerdict? Verdict,
    IReadOnlyList<AgentUsage> Usage);

internal sealed class ChatApi(HttpClient http)
{
    /// <summary>
    /// Streams the reply as events. "session" comes first, then on the multi-agent path "run" and "step". "tool" and
    /// "notice" come as they happen, then the text, "verdict", "usage", "checking" and "citations".
    /// </summary>
    /// <param name="sessionId">The conversation to continue. Null starts a new one.</param>
    public IAsyncEnumerable<SseItem<string>> StreamReplyAsync(string? sessionId, string message, CancellationToken cancellationToken) =>
        StreamAsync(new HttpRequestMessage(HttpMethod.Post, "/chat") { Content = JsonContent.Create(new { message, sessionId }) }, cancellationToken);

    /// <summary>
    /// Continues a multi-agent run that stopped. The events are as for a new reply, without "session". A run that has
    /// just been stopped takes a moment to finish stopping, so a conflict is tried again for a few seconds.
    /// </summary>
    public async IAsyncEnumerable<SseItem<string>> ResumeAsync(string runId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/chat/runs/{Uri.EscapeDataString(runId)}/resume");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode is System.Net.HttpStatusCode.Conflict && attempt < 10)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                continue;
            }

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
            {
                yield return item;
            }

            yield break;
        }
    }

    private async IAsyncEnumerable<SseItem<string>> StreamAsync(
        HttpRequestMessage request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (request)
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
            {
                yield return item;
            }
        }
    }
}

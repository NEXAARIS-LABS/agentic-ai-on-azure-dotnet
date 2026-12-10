using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Identity.Web;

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

/// <summary>A message in the conversation. Stopped is true when the person stopped the answer before it finished.</summary>
public sealed record ChatMessage(
    string Speaker,
    string Text,
    IReadOnlyList<Citation> Sources,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<ToolCall> Tools,
    IReadOnlyList<string> Notices,
    IReadOnlyList<AgentStep> Steps,
    VerifierVerdict? Verdict,
    IReadOnlyList<AgentUsage> Usage,
    bool Stopped = false);

/// <summary>
/// Calls the API as the signed-in user, with a token for them on every request. The paths are relative, so that they
/// keep the path of an address such as the gateway's chat API.
/// </summary>
internal sealed class ChatApi(HttpClient http, AuthenticationStateProvider authentication, IApiTokens tokens)
{
    /// <summary>
    /// The API's address: ChatApi:BaseAddress if set, which in Azure is the gateway's chat API, or the API found by
    /// service discovery. It always ends with a slash, or a relative path would replace the address's last segment.
    /// </summary>
    public static Uri BaseAddress(string? configured) => configured is { Length: > 0 } address
        ? new Uri(address.EndsWith('/') ? address : address + "/")
        : new Uri("https+http://api/");

    /// <summary>
    /// Streams the reply as events. "session" comes first, then on the multi-agent path "run" and "step". "tool" and
    /// "notice" come as they happen, then the text, "verdict", "usage", "refused" if the answer is the standard refusal,
    /// "checking" and "citations".
    /// </summary>
    /// <param name="sessionId">The conversation to continue. Null starts a new one.</param>
    public IAsyncEnumerable<SseItem<string>> StreamReplyAsync(string? sessionId, string message, CancellationToken cancellationToken) =>
        StreamAsync(new HttpRequestMessage(HttpMethod.Post, "chat") { Content = JsonContent.Create(new { message, sessionId }) }, cancellationToken);

    /// <summary>
    /// Continues a multi-agent run that stopped. The events are as for a new reply, without "session". A run that has
    /// just been stopped takes a moment to finish stopping, so a conflict is tried again for a few seconds.
    /// </summary>
    public async IAsyncEnumerable<SseItem<string>> ResumeAsync(string runId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"chat/runs/{Uri.EscapeDataString(runId)}/resume");
            using var response = await SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Conflict && attempt < 10)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                continue;
            }

            await EnsureSuccessAsync(response, cancellationToken);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
            {
                yield return item;
            }

            yield break;
        }
    }

    /// <summary>
    /// The chat role the API grants the signed-in user, or null if it grants none. The page shows this, not the role in
    /// the web app's own sign-in token, which with Entra ID doesn't carry the API's roles.
    /// </summary>
    /// <remarks>
    /// The client has no timeout, so that a reply can stream for as long as it takes. This lookup has its own, because the
    /// page waits for it before it renders.
    /// </remarks>
    public async Task<string?> GetRoleAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "account");
            using var response = await SendAsync(request, limit.Token);
            await EnsureSuccessAsync(response, limit.Token);
            return (await response.Content.ReadFromJsonAsync<AccountResponse>(limit.Token))?.Role;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The API didn't say which role the user has within {timeout.TotalSeconds:0} seconds.", exception);
        }
    }

    /// <summary>How long the page waits to learn the signed-in user's role before it shows "Role unknown".</summary>
    public static readonly TimeSpan RoleTimeout = TimeSpan.FromSeconds(10);

    private sealed record AccountResponse(string? Role);

    private async IAsyncEnumerable<SseItem<string>> StreamAsync(
        HttpRequestMessage request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (request)
        {
            using var response = await SendAsync(request, cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancellationToken))
            {
                yield return item;
            }
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var state = await authentication.GetAuthenticationStateAsync();
        string token;
        try
        {
            token = await tokens.GetAsync(state.User, cancellationToken);
        }
        catch (MicrosoftIdentityWebChallengeUserException exception)
        {
            // Entra ID has to see the user again before it gives a token: the page asks them to sign in again.
            throw new SignInRequiredException(exception);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    // The API explains a limit in the problem's detail, so the page can show it.
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string? detail = null;
        if (response.StatusCode is HttpStatusCode.TooManyRequests && response.Content.Headers.ContentType?.MediaType == "application/problem+json")
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            detail = problem.RootElement.TryGetProperty("detail", out var value) ? value.GetString() : null;
        }

        // A signed-in user without either chat role. Roles are assigned on the agenticai-api enterprise application.
        if (response.StatusCode is HttpStatusCode.Forbidden)
        {
            detail = "Your account has no chat role. Ask an administrator to give you Chat.DocumentsAndData or Chat.DocumentsOnly, then sign out and in again.";
        }

        throw new HttpRequestException(detail ?? $"The API answered {(int)response.StatusCode}.", null, response.StatusCode);
    }
}

/// <summary>The signed-in user has to sign in again before the API can be called for them.</summary>
public sealed class SignInRequiredException : Exception
{
    public SignInRequiredException()
        : this(null)
    {
    }

    public SignInRequiredException(Exception? innerException)
        : base("Your sign-in has expired. Sign in again to carry on.", innerException)
    {
    }

    public SignInRequiredException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

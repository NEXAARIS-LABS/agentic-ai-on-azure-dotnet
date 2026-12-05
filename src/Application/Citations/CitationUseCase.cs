using System.Text.Json;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Citations;

/// <summary>Asks the model for the text behind each statement of a reply, then checks that the text exists.</summary>
public sealed partial class CitationUseCase(
    IChatClient client, IPromptProvider prompts, IOptions<ModelOptions> options, ILogger<CitationUseCase> logger)
{
    public async Task<IReadOnlyList<Statement>> CheckAsync(
        ChatReply reply, string text, CancellationToken cancellationToken = default)
    {
        var parts = QuoteVerifier.Split(text);
        var claims = parts.Where(IsClaim).ToArray();
        if (claims.Length == 0)
        {
            return [.. parts.Select(part => new Statement(part, Support.NotNeeded))];
        }

        // Nothing to quote from, such as when no tool was called.
        if (reply.Sources.Count == 0)
        {
            return [.. parts.Select(part => new Statement(part, IsClaim(part) ? Support.Missing : Support.NotNeeded))];
        }

        using var step = KnowledgeTelemetry.Start("verify quotes");
        step?.SetTag(KnowledgeTelemetry.StatementCount, claims.Length);

        Queue<Statement> checkedClaims;
        try
        {
            var quotes = await FindQuotesAsync(reply, text, claims, cancellationToken);
            checkedClaims = new(claims.Zip(quotes, (claim, quote) => Verify(claim, quote, reply.Sources)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The answer is still useful without its sources.
            LogFailed(exception);
            checkedClaims = new(claims.Select(claim => new Statement(claim, Support.NotChecked)));
        }

        step?.SetTag(
            KnowledgeTelemetry.VerifiedCount, checkedClaims.Count(claim => claim.Support is Support.QuoteVerified));
        return [.. parts.Select(part => IsClaim(part) ? checkedClaims.Dequeue() : new Statement(part, Support.NotNeeded))];
    }

    private async Task<string[]> FindQuotesAsync(
        ChatReply reply, string text, string[] claims, CancellationToken cancellationToken)
    {
        var prompt = prompts.Render(PromptDefinition.Quotes, new Dictionary<string, string>());
        var chatOptions = prompt.CreateOptions(options.Value);
        chatOptions.ResponseFormat = ChatResponseFormat.ForJsonSchema(CreateSchema(claims.Length), "quotes");

        // Goes on with the same conversation, so the model has already read the documents. The instructions are in
        // a user message, because small models ignore a system message in the middle of a conversation.
        var statements = JsonSerializer.Serialize(
            new { statements = claims.Select(claim => claim.Trim()) }, ChatUseCase.Json);
        var response = await client.GetResponseAsync(
            [.. reply.Messages, new(ChatRole.Assistant, text), new(ChatRole.User, $"{prompt.Text}\n\n{statements}")],
            chatOptions,
            cancellationToken);

        var quotes = JsonSerializer.Deserialize<Dictionary<string, string[]>>(response.Text)?.GetValueOrDefault("quotes");
        return quotes?.Length == claims.Length
            ? quotes
            : throw new InvalidDataException("The model did not return one quote for each statement.");
    }

    private static Statement Verify(string claim, string quote, IReadOnlyList<Citation> sources) =>
        QuoteVerifier.FindSource(claim, quote, sources) is { } source
            ? new Statement(claim, Support.QuoteVerified, source.Number, QuoteVerifier.CopyFrom(source.Text, quote))
            : new Statement(claim, Support.Missing);

    // Only the whole refusal is exempt, because a sentence can also hold a fact.
    internal static bool IsClaim(string text) =>
        !string.IsNullOrWhiteSpace(text)
        && !text.Trim().TrimEnd('.').Equals(ChatUseCase.Refusal, StringComparison.OrdinalIgnoreCase);

    // Asks for exactly one quote for each statement. Otherwise small models leave some out.
    private static JsonElement CreateSchema(int count) => JsonSerializer.Deserialize<JsonElement>($$"""
        {
          "type": "object",
          "properties": {
            "quotes": { "type": "array", "minItems": {{count}}, "maxItems": {{count}}, "items": { "type": "string" } }
          },
          "required": ["quotes"],
          "additionalProperties": false
        }
        """);

    [LoggerMessage(LogLevel.Warning, "The sources of a reply could not be checked.")]
    private partial void LogFailed(Exception exception);
}

using System.Text.Json;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Safety;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Tools;

/// <summary>
/// The search_documents tool. Each passage it finds becomes a numbered source, and the call is recorded for the page.
/// The single agent and the retriever agent both use it.
/// </summary>
internal static class DocumentSearchTool
{
    public const string Name = "search_documents";

    /// <param name="agent">The agent that calls the tool, shown on the page. Null on the single-agent path.</param>
    public static AIFunction Create(
        IToolDescriptions descriptions, IKnowledgeSearch search, ModelOptions options, ChatReply reply, ToolContext context, string? agent = null)
    {
        var description = descriptions.Find(Name);
        return AIFunctionFactory.Create(
            (string query, CancellationToken cancellationToken) => SearchAsync(search, options, reply, context, agent, query, cancellationToken),
            new AIFunctionFactoryOptions
            {
                Name = description.Name,
                Description = description.Description,
                JsonSchemaCreateOptions = new AIJsonSchemaCreateOptions
                {
                    ParameterDescriptionProvider = parameter => description.Parameters.GetValueOrDefault(parameter.Name ?? ""),
                },
            });
    }

    private static async Task<JsonElement> SearchAsync(
        IKnowledgeSearch search,
        ModelOptions options,
        ChatReply reply,
        ToolContext context,
        string? agent,
        string query,
        CancellationToken cancellationToken)
    {
        if (!await context.QuestionPassedAsync())
        {
            return JsonSerializer.SerializeToElement(GuardReply.Refusal);
        }

        using var step = KnowledgeTelemetry.Start("retrieve");
        var arguments = new Dictionary<string, object?> { ["query"] = query };
        IReadOnlyList<FoundChunk> found;
        try
        {
            found = await search.SearchAsync(query, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The page and the evaluation still show that the model searched. The model is told the call failed.
            reply.Record(new ToolCall(Name, arguments, null, [], agent));
            context.Record(Name, null, ToolOutcome.Failed);
            throw;
        }

        step?.SetTag(KnowledgeTelemetry.ChunkCount, found.Count);

        var fits = TokenBudget.TakeWhileFits(found, options.MaxContextTokens, chunk => $"{chunk.Section}\n{chunk.Text}");

        // A passage that tries to instruct the model is kept from it. The page names the document it came from.
        var verdicts = await context.Checks.CheckEachSafelyAsync(
            GuardTarget.RetrievedText,
            [.. fits.Select(chunk => chunk.Text)],
            [.. fits.Select(chunk => chunk.Source)],
            reply.GuardLog,
            cancellationToken);
        var kept = fits.Where((_, index) => !verdicts[index].IsBlocked).ToList();
        foreach (var withheld in fits.Select((chunk, index) => (Chunk: chunk, Verdict: verdicts[index]))
            .Where(pair => pair.Verdict.IsBlocked)
            .GroupBy(pair => pair.Chunk.Source))
        {
            reply.Add(new WithheldPart(withheld.Key, withheld.Count(), withheld.First().Verdict.Category));
        }

        var sources = kept.Select(chunk => reply.AddSource(chunk.Source, chunk.Section, chunk.Page, chunk.Text)).ToList();
        reply.Record(new ToolCall(Name, arguments, sources.Count, sources, agent));
        context.Record(Name, sources.Count, ToolOutcome.Succeeded);

        // An element rather than a string, so that the client encodes the result only once.
        return JsonSerializer.SerializeToElement(
            new { documents = sources.Select(source => new { source.Number, source.Section, source.Text }) }, ChatUseCase.Json);
    }
}

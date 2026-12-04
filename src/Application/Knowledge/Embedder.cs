using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Knowledge;

public sealed class Embedder(
    IEmbeddingGenerator<string, Embedding<float>> generator, IOptions<EmbeddingOptions> options)
{
    public async Task<ReadOnlyMemory<float>> EmbedQuestionAsync(string question, CancellationToken cancellationToken) =>
        await generator.GenerateVectorAsync(
            options.Value.QueryPrefix + question, cancellationToken: cancellationToken);

    internal async Task<IReadOnlyList<EmbeddedChunk>> EmbedAsync(
        IReadOnlyList<Chunk> chunks, CancellationToken cancellationToken)
    {
        var embedded = new List<EmbeddedChunk>(chunks.Count);
        foreach (var batch in chunks.Chunk(options.Value.BatchSize))
        {
            var embeddings = await generator.GenerateAsync(
                batch.Select(chunk => options.Value.DocumentPrefix + chunk.SearchText),
                cancellationToken: cancellationToken);
            embedded.AddRange(batch.Zip(embeddings, (chunk, embedding) => new EmbeddedChunk(chunk, embedding.Vector)));
        }

        return embedded;
    }
}

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Knowledge;

public sealed record IndexingResult(int Indexed, int Unchanged, int Deleted, int Failed);

/// <summary>Brings the index up to date with the documents.</summary>
public sealed partial class IndexingUseCase(
    IDocumentSource source,
    IDocumentExtractor extractor,
    IChunkingStrategy chunking,
    Embedder embedder,
    IKnowledgeIndex index,
    IOptions<IndexingOptions> indexing,
    IOptions<EmbeddingOptions> embedding,
    ILogger<IndexingUseCase> logger)
{
    public async Task<IndexingResult> RunAsync(CancellationToken cancellationToken)
    {
        using var run = KnowledgeTelemetry.Start("index documents");
        var known = await index.GetDocumentsAsync(cancellationToken);
        var current = new HashSet<string>();
        var (indexed, unchanged, failed) = (0, 0, 0);

        await foreach (var document in source.ReadAsync(cancellationToken))
        {
            if (!extractor.Supports(document.Name))
            {
                LogUnsupported(document.Name);
                continue;
            }

            current.Add(document.Name);
            var hash = Hash(document);
            if (known.TryGetValue(document.Name, out var knownHash) && knownHash == hash)
            {
                unchanged++;
                continue;
            }

            try
            {
                await IndexAsync(document, hash, cancellationToken);
                indexed++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One bad document must not stop the others. The caller reports the failure.
                LogFailed(exception, document.Name);
                failed++;
            }
        }

        var deleted = known.Keys.Except(current).ToList();
        foreach (var name in deleted)
        {
            await index.DeleteAsync(name, cancellationToken);
        }

        return new IndexingResult(indexed, unchanged, deleted.Count, failed);
    }

    private async Task IndexAsync(SourceDocument document, string hash, CancellationToken cancellationToken)
    {
        IReadOnlyList<DocumentBlock> blocks;
        using (var step = KnowledgeTelemetry.Start("extract"))
        {
            step?.SetTag(KnowledgeTelemetry.DocumentName, document.Name);
            blocks = await extractor.ExtractAsync(document, cancellationToken);
        }

        IReadOnlyList<Chunk> chunks;
        using (var step = KnowledgeTelemetry.Start("chunk"))
        {
            chunks = chunking.Split(blocks);
            step?.SetTag(KnowledgeTelemetry.ChunkCount, chunks.Count);
        }

        IReadOnlyList<EmbeddedChunk> embedded;
        using (var step = KnowledgeTelemetry.Start("embed"))
        {
            step?.SetTag(KnowledgeTelemetry.ChunkCount, chunks.Count);
            embedded = await embedder.EmbedAsync(chunks, cancellationToken);
        }

        using (var step = KnowledgeTelemetry.Start("index"))
        {
            step?.SetTag(KnowledgeTelemetry.ChunkCount, chunks.Count);
            await index.SaveAsync(document.Name, hash, embedded, cancellationToken);
        }
    }

    // Includes the settings, so a document is indexed again when they change.
    private string Hash(SourceDocument document)
    {
        var settings = string.Join(
            '|',
            extractor.GetType().Name,
            chunking.GetType().Name,
            indexing.Value.ChunkLength,
            indexing.Value.OverlapLength,
            embedding.Value.Model,
            embedding.Value.DocumentPrefix);
        return Convert.ToHexString(SHA256.HashData([.. document.Content.Span, .. Encoding.UTF8.GetBytes(settings)]));
    }

    [LoggerMessage(LogLevel.Warning, "{Document} was skipped, because its file type is not supported.")]
    private partial void LogUnsupported(string document);

    [LoggerMessage(LogLevel.Error, "{Document} could not be indexed.")]
    private partial void LogFailed(Exception exception, string document);
}

namespace AgenticAi.Application.Knowledge;

/// <summary>A passage of a document, small enough to search for and to send to a model.</summary>
/// <param name="Section">The headings above the passage, such as "Leave policy > Annual leave".</param>
public sealed record Chunk(string Text, string? Section, int? Page)
{
    /// <summary>What is compared with a question. The headings often hold the words that people ask about.</summary>
    internal string SearchText => Section is null ? Text : $"{Section}\n{Text}";
}

public sealed record EmbeddedChunk(Chunk Chunk, ReadOnlyMemory<float> Embedding);

/// <summary>A passage that was found in the index.</summary>
public sealed record FoundChunk(string Id, string Source, string? Section, int? Page, string Text);

public interface IChunkingStrategy
{
    IReadOnlyList<Chunk> Split(IReadOnlyList<DocumentBlock> blocks);
}

/// <summary>Finds the passages that best match a question, best first.</summary>
public interface IKnowledgeSearch
{
    Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken);
}

/// <summary>Stores passages so that they can be searched.</summary>
public interface IKnowledgeIndex
{
    /// <summary>Each document in the index, with the hash it was saved with.</summary>
    Task<IReadOnlyDictionary<string, string>> GetDocumentsAsync(CancellationToken cancellationToken);

    /// <summary>Replaces everything stored for a document.</summary>
    Task SaveAsync(
        string source, string hash, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken);

    Task DeleteAsync(string source, CancellationToken cancellationToken);
}

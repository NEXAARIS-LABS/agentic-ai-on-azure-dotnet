namespace AgenticAi.Application.Knowledge;

public sealed record SourceDocument(string Name, ReadOnlyMemory<byte> Content);

public enum BlockKind
{
    Heading,
    Text,
    Table,
}

/// <summary>A piece of a document, in reading order. Level is the depth of a heading, starting at 1.</summary>
public sealed record DocumentBlock(BlockKind Kind, string Text, int? Page = null, int Level = 0);

/// <summary>Where the documents are kept.</summary>
public interface IDocumentSource
{
    IAsyncEnumerable<SourceDocument> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>Turns a file into text that keeps its headings and tables.</summary>
public interface IDocumentExtractor
{
    bool Supports(string name);

    Task<IReadOnlyList<DocumentBlock>> ExtractAsync(SourceDocument document, CancellationToken cancellationToken);
}

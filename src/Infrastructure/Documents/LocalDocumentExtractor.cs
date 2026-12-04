using AgenticAi.Application.Knowledge;

namespace AgenticAi.Infrastructure.Documents;

/// <summary>Reads Markdown, Word and PDF files with open-source libraries.</summary>
internal sealed class LocalDocumentExtractor : IDocumentExtractor
{
    public bool Supports(string name) => Reader(name) is not null;

    public Task<IReadOnlyList<DocumentBlock>> ExtractAsync(
        SourceDocument document, CancellationToken cancellationToken) =>
        Task.FromResult(Reader(document.Name)!(BinaryData.FromBytes(document.Content)));

    private static Func<BinaryData, IReadOnlyList<DocumentBlock>>? Reader(string name) =>
        Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".md" => MarkdownReader.Read,
            ".docx" => WordReader.Read,
            ".pdf" => PdfReader.Read,
            _ => null,
        };
}

using AgenticAi.Application.Knowledge;
using Azure;
using Azure.AI.DocumentIntelligence;

namespace AgenticAi.Infrastructure.Documents;

/// <summary>Reads documents with the layout model of Azure Document Intelligence. Not yet run against Azure.</summary>
internal sealed class AzureDocumentExtractor(DocumentIntelligenceClient client) : IDocumentExtractor
{
    public bool Supports(string name) => Path.GetExtension(name).ToLowerInvariant() is ".pdf" or ".docx" or ".md";

    public async Task<IReadOnlyList<DocumentBlock>> ExtractAsync(
        SourceDocument document, CancellationToken cancellationToken)
    {
        var content = BinaryData.FromBytes(document.Content);

        // The service doesn't read Markdown, which needs no analysis anyway.
        if (Path.GetExtension(document.Name).Equals(".md", StringComparison.OrdinalIgnoreCase))
        {
            return MarkdownReader.Read(content);
        }

        var operation = await client.AnalyzeDocumentAsync(
            WaitUntil.Completed, "prebuilt-layout", content, cancellationToken);
        var layout = operation.Value;

        // Text inside a table is also returned as paragraphs.
        var tableSpans = layout.Tables.SelectMany(table => table.Spans).ToList();
        var paragraphs = layout.Paragraphs
            .Where(paragraph => !IsPageFurniture(paragraph.Role))
            .Where(paragraph => !tableSpans.Any(table => paragraph.Spans.Any(span => Contains(table, span))))
            .Select(paragraph => (Offset: FirstOffset(paragraph.Spans), Block: ToBlock(paragraph)));
        var tables = layout.Tables.Select(table => (Offset: FirstOffset(table.Spans), Block: ToBlock(table)));

        return [.. paragraphs.Concat(tables).OrderBy(item => item.Offset).Select(item => item.Block)];
    }

    private static bool IsPageFurniture(ParagraphRole? role) =>
        role == ParagraphRole.PageHeader || role == ParagraphRole.PageFooter || role == ParagraphRole.PageNumber;

    private static DocumentBlock ToBlock(DocumentParagraph paragraph)
    {
        var page = Page(paragraph.BoundingRegions);
        return paragraph.Role == ParagraphRole.Title ? new DocumentBlock(BlockKind.Heading, paragraph.Content, page, 1)
            : paragraph.Role == ParagraphRole.SectionHeading ? new DocumentBlock(BlockKind.Heading, paragraph.Content, page, 2)
            : new DocumentBlock(BlockKind.Text, paragraph.Content, page);
    }

    private static DocumentBlock ToBlock(DocumentTable table) =>
        new(
            BlockKind.Table,
            MarkdownTable.Write(ReadRows(table)),
            Page(table.BoundingRegions));

    // A merged cell is repeated in each place it covers, so that every value stays under its header.
    private static string[][] ReadRows(DocumentTable table)
    {
        var rows = Enumerable.Range(0, table.RowCount)
            .Select(_ => Enumerable.Repeat("", table.ColumnCount).ToArray())
            .ToArray();
        foreach (var cell in table.Cells)
        {
            for (var row = cell.RowIndex; row < cell.RowIndex + (cell.RowSpan ?? 1); row++)
            {
                Array.Fill(rows[row], cell.Content, cell.ColumnIndex, cell.ColumnSpan ?? 1);
            }
        }

        return rows;
    }

    private static int? Page(IReadOnlyList<BoundingRegion> regions) => regions.Count > 0 ? regions[0].PageNumber : null;

    private static int FirstOffset(IReadOnlyList<DocumentSpan> spans) => spans.Count > 0 ? spans[0].Offset : 0;

    private static bool Contains(DocumentSpan outer, DocumentSpan inner) =>
        inner.Offset >= outer.Offset && inner.Offset < outer.Offset + outer.Length;
}

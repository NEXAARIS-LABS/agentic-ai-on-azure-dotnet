using AgenticAi.Application.Knowledge;
using Tabula;
using Tabula.Extractors;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace AgenticAi.Infrastructure.Documents;

/// <summary>Reads PDFs with one column of text. Larger text is taken as a heading, and ruled grids as tables.</summary>
internal static class PdfReader
{
    private sealed record Line(double Bottom, double Size, string Text);

    public static IReadOnlyList<DocumentBlock> Read(BinaryData content)
    {
        using var pdf = PdfDocument.Open(content.ToArray(), new ParsingOptions { ClipPaths = true });

        var pages = pdf.GetPages().Select(page => (
            page.Number,
            Words: page.GetWords().Where(word => !string.IsNullOrWhiteSpace(word.Text)).ToList(),
            Tables: FindTables(pdf, page.Number))).ToList();
        var bodySize = pages.SelectMany(page => page.Words)
            .GroupBy(Size)
            .MaxBy(group => group.Sum(word => word.Text.Length))?.Key ?? 0;
        var headingSizes = pages.SelectMany(page => page.Words)
            .Select(Size)
            .Where(size => size > bodySize * 1.15)
            .Distinct()
            .OrderDescending()
            .ToList();

        return [.. pages.SelectMany(page => ReadPage(page.Number, page.Words, page.Tables, headingSizes))];
    }

    private static IEnumerable<DocumentBlock> ReadPage(
        int number, List<Word> words, List<Table> tables, List<double> headingSizes)
    {
        var lines = words
            .Where(word => !tables.Any(table => Contains(table, word)))
            .GroupBy(word => Math.Round(word.Letters[0].StartBaseLine.Y))
            .OrderByDescending(line => line.Key)
            .Select(line => new Line(
                line.Key,
                line.Max(Size),
                string.Join(' ', line.OrderBy(word => word.BoundingBox.Left).Select(word => word.Text))));

        // A wide gap or a change of size starts a new paragraph.
        var paragraphs = new List<List<Line>>();
        foreach (var line in lines)
        {
            if (paragraphs is [.., [.., var previous] paragraph]
                && previous.Size == line.Size
                && previous.Bottom - line.Bottom < line.Size * 1.8
                && !tables.Any(table => table.Top < previous.Bottom && table.Bottom > line.Bottom))
            {
                paragraph.Add(line);
            }
            else
            {
                paragraphs.Add([line]);
            }
        }

        var text = paragraphs.Select(paragraph => (
            Position: paragraph[0].Bottom,
            Block: new DocumentBlock(
                headingSizes.Contains(paragraph[0].Size) ? BlockKind.Heading : BlockKind.Text,
                string.Join(' ', paragraph.Select(line => line.Text)),
                number,
                headingSizes.IndexOf(paragraph[0].Size) + 1)));
        var grids = tables.Select(table => (
            Position: table.Top,
            Block: new DocumentBlock(
                BlockKind.Table,
                MarkdownTable.Write(table.Rows.Select(row => row.Select(cell => cell.GetText()))),
                number)));

        return text.Concat(grids).OrderByDescending(item => item.Position).Select(item => item.Block);
    }

    // A grid with a single row or column is a box around text, not a table.
    private static List<Table> FindTables(PdfDocument pdf, int page) =>
        [
            .. new SpreadsheetExtractionAlgorithm().Extract(ObjectExtractor.Extract(pdf, page))
                .Where(table => table.RowCount > 1 && table.ColumnCount > 1),
        ];

    private static bool Contains(Table table, Word word)
    {
        var centre = word.BoundingBox.Centroid;
        return centre.X >= table.Left && centre.X <= table.Right && centre.Y >= table.Bottom && centre.Y <= table.Top;
    }

    private static double Size(Word word) => Math.Round(word.Letters[0].PointSize);
}

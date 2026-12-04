using System.Globalization;
using AgenticAi.Application.Knowledge;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace AgenticAi.Infrastructure.Documents;

internal static class WordReader
{
    private const string HeadingPrefix = "heading ";

    public static IReadOnlyList<DocumentBlock> Read(BinaryData content)
    {
        using var stream = content.ToStream();
        using var document = WordprocessingDocument.Open(stream, isEditable: false);
        var main = document.MainDocumentPart;

        // Style ids change with the language of Word. Style names don't.
        var styles = main?.StyleDefinitionsPart?.Styles?.Elements<Style>()
            .Where(style => style.StyleId?.Value is not null)
            .ToDictionary(style => style.StyleId!.Value!, style => style.StyleName?.Val?.Value ?? "") ?? [];

        var blocks = new List<DocumentBlock>();
        foreach (var element in main?.Document?.Body?.ChildElements ?? [])
        {
            switch (element)
            {
                case Table table:
                    blocks.Add(new DocumentBlock(BlockKind.Table, MarkdownTable.Write(
                        table.Elements<TableRow>().Select(row => row.Elements<TableCell>().SelectMany(ReadCell)))));
                    break;

                case Paragraph paragraph when !string.IsNullOrWhiteSpace(paragraph.InnerText):
                    var style = styles.GetValueOrDefault(paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "", "");
                    blocks.Add(HeadingLevel(style) is { } level
                        ? new DocumentBlock(BlockKind.Heading, paragraph.InnerText, Level: level)
                        : new DocumentBlock(BlockKind.Text, paragraph.InnerText));
                    break;
            }
        }

        return blocks;
    }

    private static int? HeadingLevel(string style) =>
        style.StartsWith(HeadingPrefix, StringComparison.OrdinalIgnoreCase)
        && int.TryParse(style[HeadingPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var level)
            ? level
            : null;

    // A merged cell is repeated in each column it covers, so that the rest of the row stays under its headers.
    private static IEnumerable<string> ReadCell(TableCell cell) =>
        Enumerable.Repeat(
            string.Join(' ', cell.Elements<Paragraph>().Select(paragraph => paragraph.InnerText)),
            cell.TableCellProperties?.GridSpan?.Val?.Value ?? 1);
}

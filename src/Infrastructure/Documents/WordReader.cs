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
                        table.Elements<TableRow>().Select(row => row.Elements<TableCell>().Select(cell =>
                            string.Join(' ', cell.Elements<Paragraph>().Select(paragraph => paragraph.InnerText)))))));
                    break;

                case Paragraph paragraph when !string.IsNullOrWhiteSpace(paragraph.InnerText):
                    var style = styles.GetValueOrDefault(paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "", "");
                    var isHeading = style.StartsWith(HeadingPrefix, StringComparison.OrdinalIgnoreCase);
                    blocks.Add(isHeading
                        ? new DocumentBlock(BlockKind.Heading, paragraph.InnerText,
                            Level: int.Parse(style[HeadingPrefix.Length..], CultureInfo.InvariantCulture))
                        : new DocumentBlock(BlockKind.Text, paragraph.InnerText));
                    break;
            }
        }

        return blocks;
    }
}

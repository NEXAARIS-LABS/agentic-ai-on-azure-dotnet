using AgenticAi.Application.Knowledge;
using AgenticAi.Infrastructure.Documents;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace AgenticAi.UnitTests;

public class WordReaderTests
{
    [Fact]
    public void Keeps_values_under_their_headers_when_cells_are_merged()
    {
        var blocks = Read(new Table(
            new TableRow(Cell("Bike"), Cell("Size"), Cell("Price")),
            new TableRow(Cell("All bikes", columns: 2), Cell("£5"))));

        Assert.Equal("| Bike | Size | Price |\n|---|---|---|\n| All bikes | All bikes | £5 |", Assert.Single(blocks).Text);
    }

    [Theory]
    [InlineData("heading 2", BlockKind.Heading)]
    [InlineData("Heading Appendix", BlockKind.Text)]
    public void Only_numbered_heading_styles_are_headings(string style, BlockKind expected)
    {
        var blocks = Read(new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "custom" }), new Run(new Text("Title"))), style);

        Assert.Equal(expected, Assert.Single(blocks).Kind);
    }

    private static TableCell Cell(string text, int columns = 1) =>
        new(new TableCellProperties(new GridSpan { Val = columns }), new Paragraph(new Run(new Text(text))));

    private static IReadOnlyList<DocumentBlock> Read(OpenXmlElement element, string styleName = "Normal")
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body(element));
            main.AddNewPart<StyleDefinitionsPart>().Styles =
                new Styles(new Style(new StyleName { Val = styleName }) { StyleId = "custom" });
        }

        return WordReader.Read(BinaryData.FromBytes(stream.ToArray()));
    }
}

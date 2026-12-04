using AgenticAi.Application.Knowledge;
using AgenticAi.Infrastructure.Documents;

namespace AgenticAi.UnitTests;

/// <summary>Reads the real sample documents, one of each type.</summary>
public class LocalDocumentExtractorTests
{
    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "documents");

    [Theory]
    [InlineData("price-list.md", "Hire prices", "| Heron | £8 | £18 | £75 |")]
    [InlineData("leave-policy.docx", "Annual leave", "27")]
    [InlineData("bike-guide.pdf", "Tyre pressure", "60 psi")]
    public async Task Finds_headings_text_and_whole_tables(string name, string heading, string cell)
    {
        var blocks = await ReadAsync(name);

        Assert.Contains(blocks, block => block.Kind is BlockKind.Heading && block.Text == heading);
        Assert.Contains(blocks, block => block.Kind is BlockKind.Text && block.Text.Length > 40);
        var table = Assert.Single(blocks, block => block.Kind is BlockKind.Table && block.Text.Contains(cell, StringComparison.Ordinal));
        Assert.Contains("|---|", table.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("notes.txt", false)]
    [InlineData("GUIDE.PDF", true)]
    public void Reads_only_the_file_types_it_knows(string name, bool supported)
    {
        Assert.Equal(supported, new LocalDocumentExtractor().Supports(name));
    }

    private static async Task<IReadOnlyList<DocumentBlock>> ReadAsync(string name) =>
        await new LocalDocumentExtractor().ExtractAsync(
            new SourceDocument(name, await File.ReadAllBytesAsync(Path.Combine(Samples, name), TestContext.Current.CancellationToken)),
            TestContext.Current.CancellationToken);
}

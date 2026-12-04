using AgenticAi.Application.Knowledge;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

public class StructuredChunkingTests
{
    private const int ChunkLength = 200;

    [Fact]
    public void Starts_a_chunk_at_each_heading_and_records_the_headings_above_it()
    {
        var chunks = Split(
            Heading(1, "Leave"), Text("Intro", page: 1),
            Heading(2, "Annual leave"), Text("25 days", page: 2),
            Heading(2, "Sick leave"), Text("Call us", page: 2),
            Heading(1, "Contact"), Text("Email us", page: 3));

        Assert.Equal(
            [
                new Chunk("Intro", "Leave", 1),
                new Chunk("25 days", "Leave > Annual leave", 2),
                new Chunk("Call us", "Leave > Sick leave", 2),
                new Chunk("Email us", "Contact", 3),
            ],
            chunks);
    }

    [Fact]
    public void Splits_long_text_at_spaces_and_repeats_the_last_words()
    {
        var words = Enumerable.Range(100, 200).Select(number => $"{number}").ToList();

        var chunks = Split(Text(string.Join(' ', words)));

        Assert.All(chunks, chunk => Assert.InRange(chunk.Text.Length, 1, ChunkLength));
        Assert.Equal(words, chunks.SelectMany(Words).Distinct());
        Assert.All(chunks.Zip(chunks.Skip(1)), pair => Assert.Contains(Words(pair.Second)[0], Words(pair.First)));
    }

    [Fact]
    public void Keeps_a_table_whole_even_when_it_is_longer_than_a_chunk()
    {
        var table = "| Bike | Price |\n|---|---|\n"
            + string.Join('\n', Enumerable.Range(1, 60).Select(row => $"| Bike {row} | {row} |"));

        var chunks = Split(Text("Before"), new DocumentBlock(BlockKind.Table, table), Text("After"));

        Assert.Equal(["Before", $"Before\n\n{table}", "After"], chunks.Select(chunk => chunk.Text));
    }

    private static string[] Words(Chunk chunk) => chunk.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static IReadOnlyList<Chunk> Split(params DocumentBlock[] blocks) =>
        new StructuredChunking(Options.Create(new IndexingOptions { ChunkLength = ChunkLength, OverlapLength = 20 })).Split(blocks);

    private static DocumentBlock Heading(int level, string text) => new(BlockKind.Heading, text, Level: level);

    private static DocumentBlock Text(string text, int? page = null) => new(BlockKind.Text, text, page);
}

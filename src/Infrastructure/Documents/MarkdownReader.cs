using AgenticAi.Application.Knowledge;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;

namespace AgenticAi.Infrastructure.Documents;

internal static class MarkdownReader
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();

    public static IReadOnlyList<DocumentBlock> Read(BinaryData content)
    {
        // Decoded through a reader, which drops a byte order mark.
        using var reader = new StreamReader(content.ToStream());
        var text = reader.ReadToEnd();

        return
        [
            .. Markdown.Parse(text, Pipeline)
                .Where(block => !block.Span.IsEmpty)
                .Select(block => (Block: block, Text: text.Substring(block.Span.Start, block.Span.Length)))
                .Select(item => item.Block switch
                {
                    HeadingBlock heading => new DocumentBlock(
                        BlockKind.Heading, item.Text.Trim('#', ' '), Level: heading.Level),
                    Table => new DocumentBlock(BlockKind.Table, item.Text),
                    _ => new DocumentBlock(BlockKind.Text, item.Text),
                }),
        ];
    }
}

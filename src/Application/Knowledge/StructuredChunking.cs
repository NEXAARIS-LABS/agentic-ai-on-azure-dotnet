using System.Text;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application.Knowledge;

/// <summary>Starts a new chunk at each heading, and never splits a table.</summary>
public sealed class StructuredChunking(IOptions<IndexingOptions> options) : IChunkingStrategy
{
    private const string Break = "\n\n";

    public IReadOnlyList<Chunk> Split(IReadOnlyList<DocumentBlock> blocks)
    {
        var chunks = new List<Chunk>();
        var headings = new SortedDictionary<int, string>();
        var text = new StringBuilder();
        var hasNewText = false;
        var endsWithTable = false;
        int? page = null;

        foreach (var block in blocks)
        {
            if (block.Kind is BlockKind.Heading)
            {
                Finish(overlap: 0);
                foreach (var level in headings.Keys.Where(level => level >= block.Level).ToList())
                {
                    headings.Remove(level);
                }

                headings[block.Level] = block.Text;
                continue;
            }

            foreach (var part in block.Kind is BlockKind.Table ? [block.Text] : SplitText(block.Text))
            {
                if (text.Length + Break.Length + part.Length > options.Value.ChunkLength)
                {
                    // Part of a table makes no sense without its header.
                    Finish(endsWithTable ? 0 : options.Value.OverlapLength);
                }

                page = hasNewText ? page : block.Page;
                text.Append(text.Length > 0 ? Break : "").Append(part);
                hasNewText = true;
                endsWithTable = block.Kind is BlockKind.Table;
            }
        }

        Finish(overlap: 0);
        return chunks;

        void Finish(int overlap)
        {
            var finished = text.ToString();
            if (hasNewText)
            {
                var section = headings.Count > 0 ? string.Join(" > ", headings.Values) : null;
                chunks.Add(new Chunk(finished, section, page));
            }

            text.Clear().Append(LastWords(finished, overlap));
            hasNewText = false;
        }
    }

    private static string LastWords(string text, int length)
    {
        if (text.Length <= length)
        {
            return length == 0 ? "" : text;
        }

        var start = text.IndexOf(' ', text.Length - length);
        return start < 0 ? "" : text[(start + 1)..];
    }

    // Leaves room for the overlap, so that a full part and its overlap still fit in one chunk.
    private IEnumerable<string> SplitText(string text)
    {
        var limit = options.Value.ChunkLength - options.Value.OverlapLength - Break.Length;
        while (text.Length > limit)
        {
            var end = text.LastIndexOf(' ', limit);
            end = end > 0 ? end : limit;
            yield return text[..end];
            text = text[end..].TrimStart();
        }

        yield return text;
    }
}

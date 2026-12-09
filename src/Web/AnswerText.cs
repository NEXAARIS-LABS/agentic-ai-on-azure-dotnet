using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AgenticAi.Web;

/// <summary>A block of a formatted answer. Only these kinds exist, so nothing else can reach the page.</summary>
public abstract record AnswerBlock;

public sealed record AnswerParagraph(IReadOnlyList<AnswerInline> Inlines) : AnswerBlock;

/// <summary>A heading inside an answer, from 1 to 3 whatever the model wrote, so it sits below the page's own headings.</summary>
public sealed record AnswerHeading(int Level, IReadOnlyList<AnswerInline> Inlines) : AnswerBlock;

public sealed record AnswerList(bool Ordered, int Start, IReadOnlyList<IReadOnlyList<AnswerBlock>> Items) : AnswerBlock;

public sealed record AnswerQuote(IReadOnlyList<AnswerBlock> Blocks) : AnswerBlock;

/// <summary>A code block. The markers of statements that ended inside it are shown after it.</summary>
public sealed record AnswerCode(string Text, IReadOnlyList<int> Markers) : AnswerBlock;

public sealed record AnswerTable(IReadOnlyList<AnswerTableRow> Rows) : AnswerBlock;

public sealed record AnswerTableRow(bool IsHeader, IReadOnlyList<IReadOnlyList<AnswerInline>> Cells);

public sealed record AnswerRule : AnswerBlock;

/// <summary>Part of a line of a formatted answer.</summary>
public abstract record AnswerInline;

/// <summary>Plain text, which the page escapes.</summary>
public sealed record AnswerTextRun(string Text) : AnswerInline;

public sealed record AnswerStrong(IReadOnlyList<AnswerInline> Inlines) : AnswerInline;

public sealed record AnswerEmphasis(IReadOnlyList<AnswerInline> Inlines) : AnswerInline;

public sealed record AnswerStrikethrough(IReadOnlyList<AnswerInline> Inlines) : AnswerInline;

public sealed record AnswerCodeSpan(string Text) : AnswerInline;

public sealed record AnswerLineBreak : AnswerInline;

/// <summary>Where a statement of the answer ends: its source button or "no supporting quote" goes here.</summary>
public sealed record AnswerMarker(int Statement) : AnswerInline;

/// <summary>
/// Turns an answer written in Markdown into blocks the page can show: paragraphs, headings, lists, tables, code,
/// quotes and emphasis. Nothing the model writes becomes markup. HTML is read as text. A link shows its text, and its
/// address as text when it is a web address, but can't be followed. An image shows its description, and is never
/// loaded. Statements that need a source button are marked where they end, with a character from Unicode's private
/// use area, which is first removed from the model's text so it can't fake one.
/// </summary>
public static class AnswerText
{
    private const char FirstMarker = '\uE000';
    private const int MaxMarkers = 6000;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .DisableHtml()
        .Build();

    /// <summary>
    /// The answer's blocks. With statements whose text makes up the whole answer, as the API sends them, each statement
    /// for which <paramref name="needsMarker"/> is true gets a marker where it ends.
    /// </summary>
    public static IReadOnlyList<AnswerBlock> Parse(
        string answer, IReadOnlyList<Statement>? statements = null, Func<Statement, bool>? needsMarker = null)
    {
        var source = WithMarkers(answer, statements ?? [], needsMarker ?? (_ => false));
        var document = Markdown.Parse(source, Pipeline);
        return Blocks(document);
    }

    /// <summary>The answer as the model wrote it, without anything this page added, for copying.</summary>
    public static string PlainText(string answer) => RemovePrivateUse(answer).Trim();

    internal static string WithMarkers(string answer, IReadOnlyList<Statement> statements, Func<Statement, bool> needsMarker)
    {
        var clean = RemovePrivateUse(answer);
        if (statements.Count == 0 || statements.Count > MaxMarkers || string.Concat(statements.Select(statement => statement.Text)) != answer)
        {
            return clean;
        }

        var text = new StringBuilder();
        for (var index = 0; index < statements.Count; index++)
        {
            var part = RemovePrivateUse(statements[index].Text);
            if (!needsMarker(statements[index]) || IsSyntaxOnly(part))
            {
                text.Append(part);
                continue;
            }

            text.Append(Mark(part, (char)(FirstMarker + index)));
        }

        return text.ToString();
    }

    // Puts the marker after the statement's last visible character, so it sits on the statement's own line.
    private static string Mark(string part, char marker)
    {
        var end = part.Length;
        while (end > 0 && char.IsWhiteSpace(part[end - 1]))
        {
            end--;
        }

        var lineStart = part.LastIndexOf('\n', Math.Max(0, end - 1)) + 1;
        var line = part[lineStart..end].Trim();

        // A table row keeps its shape: the marker goes inside the last cell.
        if (line.StartsWith('|') && line.EndsWith('|') && line.Length > 1)
        {
            var lastPipe = part.LastIndexOf('|', end - 1);
            return string.Concat(part.AsSpan(0, lastPipe), $" {marker}", part.AsSpan(lastPipe));
        }

        // After a code fence, a rule or a heading underline, text on the same line would change what the line is,
        // so the marker goes on a line of its own.
        if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal) || IsRuleOrUnderline(line))
        {
            return string.Concat(part.AsSpan(0, end), $"\n\n{marker}", part.AsSpan(end));
        }

        return string.Concat(part.AsSpan(0, end), marker.ToString(), part.AsSpan(end));
    }

    // A line such as "|---|:--:|", "---", "```" or "```csharp" holds no claim, so it gets no source button. A fence's
    // language would otherwise count as text, and the marker would land inside the code.
    private static bool IsSyntaxOnly(string part) =>
        part.All(character => char.IsWhiteSpace(character) || "|-:*_`~#>=+.".Contains(character)) || IsFence(part);

    private static bool IsFence(string part) =>
        part.Trim() is var line && !line.Contains('\n') && (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal));

    private static bool IsRuleOrUnderline(string line) =>
        line.Length >= 2 && line.Replace(" ", "", StringComparison.Ordinal) is var squeezed && squeezed.Distinct().Count() == 1 && "-*_=".Contains(squeezed[0]);

    private static string RemovePrivateUse(string text)
    {
        var kept = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is < '\uE000' or > '\uF8FF')
            {
                kept.Append(character);
            }
        }

        return kept.ToString();
    }

    private static List<AnswerBlock> Blocks(ContainerBlock container)
    {
        var blocks = new List<AnswerBlock>();
        foreach (var block in container)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    blocks.Add(new AnswerHeading(Math.Min(3, heading.Level), Inlines(heading.Inline)));
                    break;
                case ParagraphBlock paragraph:
                    blocks.Add(new AnswerParagraph(Inlines(paragraph.Inline)));
                    break;
                case ListBlock list:
                    var start = list.IsOrdered && int.TryParse(list.OrderedStart, out var number) ? number : 1;
                    blocks.Add(new AnswerList(
                        list.IsOrdered, start, [.. list.OfType<ListItemBlock>().Select(item => (IReadOnlyList<AnswerBlock>)Blocks(item))]));
                    break;
                case QuoteBlock quote:
                    blocks.Add(new AnswerQuote(Blocks(quote)));
                    break;
                case Table table:
                    blocks.Add(new AnswerTable([.. table.OfType<TableRow>().Select(row => new AnswerTableRow(
                        row.IsHeader,
                        [.. row.OfType<TableCell>().Select(cell => (IReadOnlyList<AnswerInline>)[.. cell.OfType<ParagraphBlock>().SelectMany(paragraph => Inlines(paragraph.Inline))])]))]));
                    break;
                case CodeBlock code:
                    var (codeText, codeMarkers) = TakeMarkers(code.Lines.ToString());
                    blocks.Add(new AnswerCode(codeText, codeMarkers));
                    break;
                case ThematicBreakBlock:
                    blocks.Add(new AnswerRule());
                    break;
                case ContainerBlock other:
                    blocks.AddRange(Blocks(other));
                    break;
                case LeafBlock leaf when leaf.Inline is not null:
                    blocks.Add(new AnswerParagraph(Inlines(leaf.Inline)));
                    break;
                default:
                    // Anything else, such as a link reference definition, shows nothing.
                    break;
            }
        }

        return blocks;
    }

    private static List<AnswerInline> Inlines(ContainerInline? container)
    {
        var inlines = new List<AnswerInline>();
        if (container is null)
        {
            return inlines;
        }

        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    AddText(inlines, literal.Content.ToString());
                    break;
                case HtmlEntityInline entity:
                    // An entity such as &#xE000; decodes to a marker character, so it is removed like any other.
                    AddText(inlines, RemovePrivateUse(entity.Transcoded.ToString()));
                    break;
                case CodeInline code:
                    var (codeText, codeMarkers) = TakeMarkers(code.Content);
                    inlines.Add(new AnswerCodeSpan(codeText));
                    inlines.AddRange(codeMarkers.Select(marker => new AnswerMarker(marker)));
                    break;
                case LineBreakInline lineBreak:
                    inlines.Add(lineBreak.IsHard ? new AnswerLineBreak() : new AnswerTextRun(" "));
                    break;
                case EmphasisInline emphasis:
                    var children = Inlines(emphasis);
                    inlines.Add(emphasis.DelimiterChar == '~' ? new AnswerStrikethrough(children)
                        : emphasis.DelimiterCount >= 2 ? new AnswerStrong(children)
                        : new AnswerEmphasis(children));
                    break;
                case LinkInline { IsImage: true } image:
                    var description = string.Concat(Inlines(image).OfType<AnswerTextRun>().Select(run => run.Text));
                    inlines.Add(new AnswerTextRun(description.Length > 0 ? $"[image: {description}]" : "[image]"));
                    break;
                case LinkInline link:
                    inlines.AddRange(Inlines(link));
                    if (IsWebAddress(link.Url) && !string.Concat(Inlines(link).OfType<AnswerTextRun>().Select(run => run.Text)).Contains(link.Url!, StringComparison.Ordinal))
                    {
                        inlines.Add(new AnswerTextRun($" ({link.Url})"));
                    }

                    break;
                case AutolinkInline autolink:
                    AddText(inlines, RemovePrivateUse(autolink.Url));
                    break;
                case DelimiterInline delimiter:
                    // A delimiter left unmatched is shown as written.
                    AddText(inlines, delimiter.ToLiteral());
                    break;
                case ContainerInline other:
                    inlines.AddRange(Inlines(other));
                    break;
                default:
                    // Nothing else is shown: HTML is read as text, so no other kind should appear.
                    break;
            }
        }

        return inlines;
    }

    private static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

    // Splits text at the markers in it.
    private static void AddText(List<AnswerInline> inlines, string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is >= FirstMarker and < (char)(FirstMarker + MaxMarkers))
            {
                if (index > start)
                {
                    inlines.Add(new AnswerTextRun(text[start..index]));
                }

                inlines.Add(new AnswerMarker(text[index] - FirstMarker));
                start = index + 1;
            }
        }

        if (start < text.Length)
        {
            inlines.Add(new AnswerTextRun(text[start..]));
        }
    }

    private static (string Text, IReadOnlyList<int> Markers) TakeMarkers(string text)
    {
        var markers = new List<int>();
        var kept = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is >= FirstMarker and < (char)(FirstMarker + MaxMarkers))
            {
                markers.Add(character - FirstMarker);
            }
            else
            {
                kept.Append(character);
            }
        }

        return (kept.ToString().TrimEnd('\n', ' '), markers);
    }
}

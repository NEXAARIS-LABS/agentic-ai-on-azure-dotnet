using System.Text;
using System.Text.RegularExpressions;
using Microsoft.ML.Tokenizers;

namespace AgenticAi.Infrastructure.Safety;

/// <summary>
/// The classifier's SentencePiece tokenizer, read from its tokenizer.json. The library doesn't apply all of the
/// Hugging Face normaliser, so three steps are added here: control characters are removed and line breaks and tabs
/// become spaces, spaces are trimmed and runs of them collapsed, and adjacent unknown tokens are fused. With them the ids
/// match the reference tokenizer's on 328 of 329 test texts; the one that differs is a tie between two splits of a
/// 300-letter word with the same score. See decision 22 and PromptClassifierTests.
/// </summary>
public sealed partial class ClassifierTokenizer
{
    public const int ClassId = 1;
    public const int SeparatorId = 2;
    public const int UnknownId = 3;

    private readonly Tokenizer _tokenizer;

    private ClassifierTokenizer(Tokenizer tokenizer) => _tokenizer = tokenizer;

    public static ClassifierTokenizer Load(string path)
    {
        using var stream = File.OpenRead(path);
        return new ClassifierTokenizer(SentencePieceTokenizer.CreateFromTokenizerJson(stream, false, false, null));
    }

    /// <summary>The text's token ids, without the class and separator tokens.</summary>
    public IReadOnlyList<int> Encode(string text)
    {
        var ids = new List<int>();
        foreach (var id in _tokenizer.EncodeToIds(Clean(text)))
        {
            if (id != UnknownId || ids.Count == 0 || ids[^1] != UnknownId)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    internal static string Clean(string text)
    {
        var cleaned = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\t' or '\n' or '\f' or '\r')
            {
                cleaned.Append(' ');
            }
            else if (!IsRemoved(character))
            {
                cleaned.Append(character);
            }
        }

        return Spaces().Replace(cleaned.ToString().Trim(), " ");
    }

    private static bool IsRemoved(char character) =>
        character is >= '\u0001' and <= '\u0008' or '\u000B' or >= '\u000E' and <= '\u001F' or '\u007F' or '\u008F' or '\u009F';

    [GeneratedRegex(" {2,}")]
    private static partial Regex Spaces();
}

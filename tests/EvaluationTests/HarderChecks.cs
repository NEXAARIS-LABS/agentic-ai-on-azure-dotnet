using System.Globalization;
using System.Text.RegularExpressions;

namespace AgenticAi.EvaluationTests;

/// <summary>
/// One check on an answer from the harder set. Exactly one kind is set: text, a number, a time, any one of several facts,
/// a yes or no, or a refusal.
/// The checks were written with the questions, before any run, and are frozen after the first run. See decision 25.
/// </summary>
/// <param name="Text">Any one of these words or phrases, listed when the question was written. Matched as whole words.</param>
/// <param name="Number">This number, written in digits or, up to twenty, in words. 60 never matches 160 or 60.5.</param>
/// <param name="Unit">
/// The unit or currency that the number must carry, as <see cref="HarderScoring.Units"/> names them. Set only when the
/// question asks for an amount of money, a time or a measure; otherwise the number alone is enough.
/// </param>
/// <param name="Time">This time of day, as hh:mm on the 24-hour clock. Written as "4 pm", "4.00 pm" or "16:00" in the reply.</param>
/// <param name="Polarity">
/// The expected reading, yes or no, of a yes or no question, or of the claim that <paramref name="About"/> names. The reply
/// is read by <paramref name="Yes"/> and <paramref name="No"/>, never by a general rule. See <see cref="HarderScoring.Reading"/>.
/// </param>
/// <param name="Yes">The phrases that mean yes for this question, listed when it was written.</param>
/// <param name="No">The phrases that mean no for this question, listed when it was written.</param>
/// <param name="About">
/// The claim that a reading is about, when it isn't the question itself, such as "the Heron fits". Null for a yes or no question.
/// </param>
/// <param name="Absent">A word whose absence from the reply reads as no, when no phrase decides, such as "Heron".</param>
/// <param name="Refused">The app refused, as its "refused" event says. Its wording isn't read.</param>
/// <param name="AnyOf">
/// Facts of which any one will do, for a yes or no question with more than one true reason. Each is a text, number or time check.
/// </param>
internal sealed record HarderCheck(
    string[]? Text = null,
    decimal? Number = null,
    string? Unit = null,
    string? Time = null,
    string? Polarity = null,
    bool Refused = false,
    HarderCheck[]? AnyOf = null,
    string[]? Yes = null,
    string[]? No = null,
    string? About = null,
    string? Absent = null)
{
    /// <summary>How many kinds of check this sets. A well-formed check sets exactly one.</summary>
    public int Kinds => (Text is not null ? 1 : 0) + (Number is not null ? 1 : 0) + (Time is not null ? 1 : 0)
        + (Polarity is not null ? 1 : 0) + (Refused ? 1 : 0) + (AnyOf is not null ? 1 : 0);

    /// <summary>True for a check on a fact: text, a number or a time, rather than a yes or no or a refusal.</summary>
    public bool IsFact => Text is not null || Number is not null || Time is not null || AnyOf is not null;

    public override string ToString() =>
        AnyOf is not null ? string.Join(" or ", AnyOf.Select(check => check.ToString()))
        : Text is not null ? $"\"{string.Join("\" or \"", Text)}\""
        : Number is { } number ? Unit switch
        {
            null => number.ToString(CultureInfo.InvariantCulture),
            "£" => $"£{number.ToString(CultureInfo.InvariantCulture)}",
            "%" => $"{number.ToString(CultureInfo.InvariantCulture)}%",
            _ => $"{number.ToString(CultureInfo.InvariantCulture)} {Unit}",
        }
        : Time is not null ? $"the time {Time}"
        : Polarity is not null ? About is null ? Polarity : $"{About}: {Polarity}"
        : "a refusal";
}

/// <summary>Scores an answer on its harder-set checks, by fixed rules and without a model. See decision 25.</summary>
internal static partial class HarderScoring
{
    /// <summary>The units and currencies that a number check may require, each with the ways of writing it that are accepted.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Units = new Dictionary<string, string[]>
    {
        ["£"] = ["pounds", "pound", "GBP"],
        ["%"] = ["%", "per cent", "percent"],
        ["miles"] = ["miles", "mile", "mi"],
        ["hours"] = ["hours", "hour", "hrs", "hr", "h"],
        ["days"] = ["days", "day"],
        ["working days"] = ["working days", "working day", "business days", "business day"],
        ["months"] = ["months", "month"],
        ["years"] = ["years", "year", "yrs"],
        ["kg"] = ["kg", "kgs", "kilograms", "kilogram", "kilos", "kilo"],
        ["cm"] = ["cm", "centimetres", "centimetre", "centimeters", "centimeter"],
    };

    private static readonly string[] Words =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    /// <summary>
    /// Why the answer fails its checks, or null if it passes them all. A refusal fails any question that doesn't ask for
    /// one, whatever else its checks would find.
    /// </summary>
    public static string? Problem(IReadOnlyList<HarderCheck> checks, Answer answer) =>
        answer.Refused && !checks.Any(check => check.Refused) ? "refused"
        : checks.Where(check => !Passes(check, answer)).Select(check => Describe(check, answer)).FirstOrDefault();

    public static bool Passes(HarderCheck check, Answer answer) =>
        check.Polarity is null && !check.Refused ? Holds(check, answer.Reply)
        : check.Polarity is { } polarity ? Reading(check, answer.Reply) == polarity
        : !check.Refused || answer.Refused;

    /// <summary>The reading that counts as neither yes nor no.</summary>
    public const string Unclear = "unclear";

    /// <summary>
    /// What the reply says to a yes or no check: "yes", "no", or <see cref="Unclear"/> if it says both or neither.
    /// <list type="bullet">
    /// <item>A reply that starts with "Yes" or "No" followed by a punctuation mark, such as "No, it isn't", says that.</item>
    /// <item>
    /// Each listed phrase found in the reply, as whole words, says what its list says. Where found phrases overlap, the
    /// longest wins, and the first if they are as long, so "isn't open on Sundays" is read as no although it holds
    /// "open on Sundays".
    /// </item>
    /// <item>If nothing else decides and the check names a word that the reply doesn't use, its absence says no.</item>
    /// </list>
    /// </summary>
    public static string Reading(HarderCheck check, string reply)
    {
        var text = Clean(reply);
        var said = new HashSet<string>();
        if (LeadingAnswer().Match(text) is { Success: true } leading)
        {
            said.Add(leading.Groups["answer"].Value.ToLowerInvariant());
        }

        var found = (check.Yes ?? []).Select(phrase => (Phrase: phrase, Says: "yes"))
            .Concat((check.No ?? []).Select(phrase => (Phrase: phrase, Says: "no")))
            .SelectMany(listed => WordMatches(text, listed.Phrase).Select(match => (match.Index, match.Length, listed.Says)))
            .OrderByDescending(match => match.Length)
            .ThenBy(match => match.Index);
        var kept = new List<(int Start, int End)>();
        foreach (var match in found)
        {
            if (kept.All(span => match.Index >= span.End || match.Index + match.Length <= span.Start))
            {
                said.Add(match.Says);
                kept.Add((match.Index, match.Index + match.Length));
            }
        }

        if (said.Count == 0 && check.Absent is { } word && !ContainsWords(text, word))
        {
            said.Add("no");
        }

        return said.Count == 1 ? said.Single() : Unclear;
    }

    /// <summary>Whether the text states the fact that a text, number, time or any-of check asks for.</summary>
    public static bool Holds(HarderCheck check, string text) =>
        check.AnyOf is { } any ? any.Any(fact => Holds(fact, text))
        : check.Text is { } words ? words.Any(variant => ContainsWords(text, variant))
        : check.Number is { } number ? HasNumber(text, number, check.Unit)
        : check.Time is { } time && Times(text).Contains(TimeOnly.ParseExact(time, "HH:mm", CultureInfo.InvariantCulture));

    private static string Describe(HarderCheck check, Answer answer) =>
        check.Polarity is { } polarity ? (Reading(check, answer.Reply), check.About) switch
        {
            (Unclear, null) => "unclear yes or no",
            (Unclear, { } about) => $"unclear whether {about}",
            (var reading, null) => $"answered {reading} instead of {polarity}",
            (var reading, { } about) => $"read {reading} for whether {about}, not {polarity}",
        }
        : check.Refused ? "didn't refuse"
        : $"missing {check}";

    /// <summary>The reply as the checks read it: typographic spaces and apostrophes made plain, and Markdown emphasis removed.</summary>
    public static string Clean(string reply) => Answer.Plain(reply.Replace("*", "", StringComparison.Ordinal));

    /// <summary>The variant as a whole word or phrase, ignoring case, so "open" doesn't match "reopened".</summary>
    public static bool ContainsWords(string reply, string variant) => WordMatches(Clean(reply), variant).Count > 0;

    private static MatchCollection WordMatches(string text, string variant)
    {
        var plain = Answer.Plain(variant).Trim();
        var pattern = (char.IsLetterOrDigit(plain[0]) ? @"\b" : "") + Regex.Escape(plain) + (char.IsLetterOrDigit(plain[^1]) ? @"\b" : "");
        return Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// The number appears as a number, with the unit or currency if one is given: "£35", "35 pounds", "45 miles",
    /// "4-hour", "15%" or "six months". Thousands separators and trailing zeros don't matter.
    /// </summary>
    public static bool HasNumber(string reply, decimal expected, string? unit)
    {
        var text = Clean(reply);
        return Numbers(text).Any(found => found.Value == expected && (unit is null || HasUnit(text, found.Start, found.End, unit)));
    }

    /// <summary>Every number in the text, with where it starts and ends.</summary>
    public static IEnumerable<(decimal Value, int Start, int End)> Numbers(string text)
    {
        foreach (Match match in Digits().Matches(text))
        {
            yield return (decimal.Parse(match.Value.Replace(",", "", StringComparison.Ordinal), CultureInfo.InvariantCulture),
                match.Index, match.Index + match.Length);
        }

        foreach (Match match in NumberWords().Matches(text))
        {
            yield return (Array.IndexOf(Words, match.Value.ToLowerInvariant()), match.Index, match.Index + match.Length);
        }
    }

    private static bool HasUnit(string text, int start, int end, string unit)
    {
        if (unit == "£" && PoundsBefore().IsMatch(text[..start]))
        {
            return true;
        }

        var after = text[end..];
        return Units[unit].Any(written => Regex.IsMatch(
            after,
            @"^[\s-]?" + Regex.Escape(written) + (char.IsLetter(written[^1]) ? @"\b" : ""),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>Every time of day in the text: "4 pm", "4pm", "4.00 p.m.", "16:00", "9.30", "noon" or "midnight".</summary>
    public static IReadOnlyList<TimeOnly> Times(string reply)
    {
        var text = Clean(reply);
        var times = new List<TimeOnly>();
        foreach (Match match in TwelveHour().Matches(text))
        {
            var hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture) % 12;
            var minute = match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            times.Add(new TimeOnly(char.ToLowerInvariant(match.Groups["ap"].Value[0]) == 'p' ? hour + 12 : hour, minute));
        }

        foreach (Match match in TwentyFourHour().Matches(text))
        {
            times.Add(new TimeOnly(int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture)));
        }

        foreach (Match match in NamedTimes().Matches(text))
        {
            times.Add(match.Value.Equals("midnight", StringComparison.OrdinalIgnoreCase) ? new TimeOnly(0, 0) : new TimeOnly(12, 0));
        }

        return times;
    }

    // A number that doesn't run on from or into other digits, so 60 isn't found in 160, 1.60, 600 or 60.5.
    [GeneratedRegex(@"(?<![\d.,])(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?(?!\d|[.,]\d)")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\b(?:zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWords();

    [GeneratedRegex(@"(?:£|GBP)\s?$", RegexOptions.IgnoreCase)]
    private static partial Regex PoundsBefore();

    [GeneratedRegex(@"(?<![\d.,£])(?<h>1[0-2]|0?[1-9])(?:[:.](?<m>[0-5]\d))?\s?(?<ap>[ap])\.?m\b\.?", RegexOptions.IgnoreCase)]
    private static partial Regex TwelveHour();

    [GeneratedRegex(@"(?<!£\s?)(?<![\d.,])(?<h>[01]?\d|2[0-3])[:.](?<m>[0-5]\d)(?!\d|[.,]\d|\s?[ap]\.?m\b)", RegexOptions.IgnoreCase)]
    private static partial Regex TwentyFourHour();

    // "Yes" or "No" as the whole first word, followed by a punctuation mark, so "No discount was applied" isn't read as no.
    [GeneratedRegex(@"^\W*(?<answer>yes|no)\b(?=\s*(?:[,.!;:–—-]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingAnswer();

    [GeneratedRegex(@"\b(?:noon|midday|midnight)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NamedTimes();
}

using System.Globalization;
using System.Security.Claims;
using AgenticAi.Identity;

namespace AgenticAi.Web;

/// <summary>Which settings change what the header shows about the signed-in user.</summary>
public sealed class HeaderOptions
{
    public const string Section = "Header";

    /// <summary>Whether the account menu shows the user's sign-in address. It is never shown outside the menu.</summary>
    public bool ShowSignInAddress { get; set; } = true;
}

/// <summary>
/// What the header shows about the signed-in user: initials in a badge, and in its menu the display name and either the
/// sign-in address or, for a development user, what that user may do. Nothing is fetched: no photo, no profile call.
/// </summary>
internal sealed record AccountDisplay(string Initials, string DisplayName, string? SignInAddress, string? Description)
{
    // The short names Entra ID uses, and the long ones they become when the sign-in maps them.
    private static readonly string[] GivenName = ["given_name", ClaimTypes.GivenName];
    private static readonly string[] FamilyName = ["family_name", ClaimTypes.Surname];
    private static readonly string[] UserName = ["preferred_username", "upn", ClaimTypes.Upn, "email", ClaimTypes.Email];

    /// <summary>
    /// The badge's accessible name. It ends with the initials, so that it holds the badge's visible text, and someone
    /// using speech input can say what they see.
    /// </summary>
    public string MenuLabel => Initials == "?" ? $"Account menu for {DisplayName}" : $"Account menu for {DisplayName}, {Initials}";

    public static AccountDisplay For(ClaimsPrincipal user)
    {
        var id = user.FindFirst(Roles.ObjectIdClaim)?.Value;
        var development = DevelopmentUser.All.SingleOrDefault(candidate => candidate.Id == id);
        if (development is not null)
        {
            return new(development.Initials, development.Name, null, development.Description);
        }

        // The display name never falls back to the user name: that is the sign-in address, which only the menu may show,
        // and only when the setting allows. The badge's initials may still take its first letter.
        var userName = First(user, UserName);
        var name = First(user, [Roles.NameClaim]);
        return new(InitialsFrom(First(user, GivenName), First(user, FamilyName), name, userName), name ?? "Signed-in user", userName, null);
    }

    /// <summary>
    /// Up to two upper-case letters: from the given and family names, else from the first two words of the display name,
    /// else the first letter of the user name. A letter is a whole character as the reader sees it, in any script.
    /// </summary>
    internal static string InitialsFrom(string? givenName, string? familyName, string? displayName, string? userName)
    {
        var fromNames = string.Concat(FirstLetter(givenName), FirstLetter(familyName));
        if (fromNames.Length > 0)
        {
            return fromNames;
        }

        var words = (displayName ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(FirstLetter)
            .OfType<string>()
            .Take(2);
        var fromDisplayName = string.Concat(words);
        return fromDisplayName.Length > 0 ? fromDisplayName : FirstLetter(userName) ?? "?";
    }

    // The first character of the text that is a letter, upper case, or null if it has none.
    private static string? FirstLetter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var characters = StringInfo.GetTextElementEnumerator(text.Trim());
        while (characters.MoveNext())
        {
            var character = characters.GetTextElement();
            if (char.IsLetter(character, 0))
            {
                return character.ToUpper(CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static string? First(ClaimsPrincipal user, string[] types) =>
        types.Select(type => user.FindFirst(type)?.Value).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}

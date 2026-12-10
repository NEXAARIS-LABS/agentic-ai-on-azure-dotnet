using System.Security.Claims;
using AgenticAi.Identity;
using AgenticAi.Web;

namespace AgenticAi.UnitTests;

/// <summary>The initials in the header's badge, and what its menu says. Every name here is made up.</summary>
public sealed class AccountDisplayTests
{
    [Theory]
    [InlineData("Ada", "Lovelace", "Someone Else", "ada@example.test", "AL")]
    [InlineData("ada", "lovelace", null, null, "AL")]
    [InlineData("Ada", null, "Someone Else", null, "A")]
    [InlineData(null, "Lovelace", "Someone Else", null, "L")]
    [InlineData(null, null, "Ada Lovelace", "someone@example.test", "AL")]
    [InlineData(null, null, "Ada King Lovelace", null, "AK")]
    [InlineData(" ", "  ", "Ada Lovelace", null, "AL")]
    public void Takes_the_initials_from_the_names_then_the_display_name(
        string? givenName, string? familyName, string? displayName, string? userName, string expected) =>
        Assert.Equal(expected, AccountDisplay.InitialsFrom(givenName, familyName, displayName, userName));

    [Fact]
    public void Takes_one_letter_from_a_single_word_name() =>
        Assert.Equal("A", AccountDisplay.InitialsFrom(null, null, "Ada", "someone@example.test"));

    [Theory]
    [InlineData(null, "ada@example.test", "A")]
    [InlineData("", "ada@example.test", "A")]
    [InlineData("🚲 ✳", "ada@example.test", "A")]
    [InlineData(null, null, "?")]
    [InlineData(null, "1234", "?")]
    public void Falls_back_to_the_user_name_when_there_is_no_name(string? displayName, string? userName, string expected) =>
        Assert.Equal(expected, AccountDisplay.InitialsFrom(null, null, displayName, userName));

    [Theory]
    [InlineData("Αλέξανδρος Παπαδόπουλος", "ΑΠ")]
    [InlineData("иван петров", "ИП")]
    [InlineData("山田 太郎", "山太")]
    [InlineData("山田太郎", "山")]
    [InlineData("محمد علي", "مع")]
    [InlineData("émile zola", "ÉZ")]
    [InlineData("𠀋𠀋 Ada", "𠀋A")]
    [InlineData("🚲 Ada Lovelace", "AL")]
    public void Takes_whole_letters_in_any_script(string displayName, string expected) =>
        Assert.Equal(expected, AccountDisplay.InitialsFrom(null, null, displayName, null));

    [Fact]
    public void Reads_the_names_whether_or_not_the_sign_in_mapped_their_claim_types()
    {
        var mapped = User(new Claim(ClaimTypes.GivenName, "Ada"), new Claim(ClaimTypes.Surname, "Lovelace"), new Claim("name", "Ada Lovelace"));
        var short_ = User(new Claim("given_name", "Ada"), new Claim("family_name", "Lovelace"), new Claim("preferred_username", "ada@example.test"));

        Assert.Equal("AL", AccountDisplay.For(mapped).Initials);
        Assert.Equal("Ada Lovelace", AccountDisplay.For(mapped).DisplayName);
        var display = AccountDisplay.For(short_);
        Assert.Equal("AL", display.Initials);
        Assert.Equal("ada@example.test", display.SignInAddress);

        // Not the address, which may be hidden: the display name is never the user name.
        Assert.Equal("Signed-in user", display.DisplayName);
        Assert.Equal("Account menu for Signed-in user, AL", display.MenuLabel);
    }

    [Theory]
    [InlineData("development-documents-and-data", "DD", "May search the documents and use the customer, hire and ticket data.")]
    [InlineData("development-documents-only", "DO", "May search the documents only.")]
    public void Gives_the_development_users_initials_and_their_description(string id, string initials, string description)
    {
        var display = AccountDisplay.For(User(new Claim(Roles.ObjectIdClaim, id), new Claim(Roles.NameClaim, "Development user")));

        Assert.Equal(initials, display.Initials);
        Assert.Equal(description, display.Description);
        Assert.Null(display.SignInAddress);
    }

    private static ClaimsPrincipal User(params Claim[] claims) => new(new ClaimsIdentity(claims, "test", Roles.NameClaim, Roles.RoleClaim));
}

using AgenticAi.Identity;
using AgenticAi.Web;

namespace AgenticAi.UnitTests;

public class BrandingTests
{
    private static readonly BrandingValidation Validation = new();

    [Fact]
    public void Defaults_to_a_neutral_name_and_a_link_to_the_source()
    {
        var branding = new BrandingOptions();

        Assert.Equal("Agentic AI on Azure", branding.Name);
        Assert.Equal("Source on GitHub", branding.FooterText);
        Assert.Equal(new Uri(BrandingOptions.DefaultFooterUrl), branding.FooterLink);
        Assert.True(Validation.Validate(null, branding).Succeeded);
    }

    [Fact]
    public void Allows_no_footer_link_when_both_settings_are_empty()
    {
        var branding = new BrandingOptions { FooterText = "", FooterUrl = "" };

        Assert.True(Validation.Validate(null, branding).Succeeded);
        Assert.Null(branding.FooterLink);
    }

    [Theory]
    [InlineData("Source", "")]
    [InlineData("", "https://example.com/")]
    [InlineData("Source", "http://example.com/")]
    [InlineData("Source", "javascript:alert(1)")]
    [InlineData("Source", "/relative/path")]
    [InlineData("Source", "https://user:secret@example.com/")]
    public void Refuses_a_footer_link_that_isnt_safe_or_complete(string text, string url)
    {
        var result = Validation.Validate(null, new BrandingOptions { FooterText = text, FooterUrl = url });

        Assert.True(result.Failed);
        Assert.Contains("Branding:Footer", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Refuses_an_empty_example(string example)
    {
        var result = Validation.Validate(null, new BrandingOptions { DataExamples = ["How many tickets are open?", example] });

        Assert.True(result.Failed);
        Assert.Contains("Branding:DataExamples", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Offers_two_data_questions_and_one_document_question_to_a_role_that_may_use_the_data()
    {
        var examples = new BrandingOptions().ExamplesFor(mayUseData: true);

        Assert.Equal(["How many support tickets are open?", "Which bike was hired most often in June 2026?", "How much does it cost to hire a Kestrel for a week?"], examples);
    }

    [Fact]
    public void Offers_only_document_questions_to_a_role_that_may_not_use_the_data()
    {
        var examples = new BrandingOptions().ExamplesFor(mayUseData: false);

        Assert.Equal(3, examples.Count);
        Assert.DoesNotContain("How many support tickets are open?", examples);
    }

    [Fact]
    public void Uses_the_examples_from_the_settings_in_place_of_the_samples()
    {
        var branding = new BrandingOptions { DataExamples = ["Data question?"], DocumentExamples = ["Document question?"] };

        Assert.Equal(["Data question?", "Document question?"], branding.ExamplesFor(mayUseData: true));
        Assert.Equal(["Document question?"], branding.ExamplesFor(mayUseData: false));
    }

    [Theory]
    [InlineData(Roles.DocumentsAndData, RoleState.DocumentsAndData, "Documents and data")]
    [InlineData(Roles.DocumentsOnly, RoleState.DocumentsOnly, "Documents only")]
    [InlineData(null, RoleState.None, "No chat role")]
    [InlineData("Something.Else", RoleState.None, "No chat role")]
    public void Names_the_role_the_API_grants(string? role, RoleState state, string words)
    {
        Assert.Equal(state, AccountRole.Read(role));
        Assert.Equal(words, AccountRole.Describe(state));
    }

    [Fact]
    public void Says_when_the_role_is_unknown()
    {
        Assert.Equal("Role unknown", AccountRole.Describe(RoleState.Unknown));
    }

    [Fact]
    public void Lets_the_page_load_only_its_own_script_styles_and_images()
    {
        var policy = SecurityHeaders.ContentSecurityPolicy(new AuthOptions { Mode = AuthMode.Development });

        Assert.Equal(
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
            policy);
    }

    [Fact]
    public void Lets_a_form_go_on_to_the_sign_in_service_with_Entra_ID()
    {
        var policy = SecurityHeaders.ContentSecurityPolicy(new AuthOptions { Mode = AuthMode.Entra });

        Assert.Contains("form-action 'self' https://login.microsoftonline.com;", policy, StringComparison.Ordinal);
    }
}

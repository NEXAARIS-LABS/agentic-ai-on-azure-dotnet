using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace AgenticAi.Web;

/// <summary>
/// What the page calls itself and links to, from the Branding section of the settings, so that a fork can change it
/// without changing code. Every value is shown as plain text. There is no logo.
/// </summary>
public sealed class BrandingOptions
{
    public const string Section = "Branding";

    public const string DefaultName = "Agentic AI on Azure";

    public const string DefaultFooterUrl = "https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet";

    /// <summary>The name in the header, the browser tab and the sign-in page.</summary>
    [Required(AllowEmptyStrings = false)]
    [MaxLength(60)]
    public string Name { get; set; } = DefaultName;

    /// <summary>The line under the name before the first question.</summary>
    [MaxLength(300)]
    public string Description { get; set; } =
        "Ask about Ostlemere Cycle Hire, a fictional company. Answers come only from its sample documents and its customer, hire and ticket data.";

    /// <summary>The footer link's text. Empty, with an empty address, for no link.</summary>
    [MaxLength(60)]
    public string FooterText { get; set; } = "Source on GitHub";

    /// <summary>The footer link's address: an absolute https address. Empty, with empty text, for no link.</summary>
    [MaxLength(2048)]
    public string FooterUrl { get; set; } = DefaultFooterUrl;

    /// <summary>
    /// Questions about the data, offered on an empty chat to a user who may use it. Null for the defaults, which fit the
    /// sample data. They aren't set here, because the settings binder would add to a list rather than replace it.
    /// </summary>
    public string[]? DataExamples { get; set; }

    /// <summary>Questions about the documents, offered on an empty chat to every user. Null for the defaults.</summary>
    public string[]? DocumentExamples { get; set; }

    // Each default example is asked by the evaluation gate, as the role that sees it, and must be answered right on the
    // small profile. Each must also be in the gate's tools or documents set, with its expected answer. See decision 23.
    private static readonly string[] SampleDataExamples = ["Which bikes has Maya Patel hired?", "When did Priya Shah become a customer?"];

    private static readonly string[] SampleDocumentExamples =
    [
        "How much does it cost to hire a Kestrel for a week?",
        "What time does Castle Gate close in winter?",
        "How long does a refund take to reach the customer's card?",
    ];

    /// <summary>The footer link, or null when there is none.</summary>
    public Uri? FooterLink => FooterUrl.Length > 0 ? new Uri(FooterUrl, UriKind.Absolute) : null;

    /// <summary>The examples for a role: two about the data and one document question, or three document questions.</summary>
    public IReadOnlyList<string> ExamplesFor(bool mayUseData) => mayUseData
        ? [.. (DataExamples ?? SampleDataExamples).Take(2), .. (DocumentExamples ?? SampleDocumentExamples).Take(1)]
        : [.. (DocumentExamples ?? SampleDocumentExamples).Take(3)];
}

/// <summary>Stops the app at startup, naming the setting, if the branding can't be shown safely.</summary>
internal sealed class BrandingValidation : IValidateOptions<BrandingOptions>
{
    public ValidateOptionsResult Validate(string? name, BrandingOptions options)
    {
        var failures = new List<string>();
        if (options.FooterText.Length > 0 != options.FooterUrl.Length > 0)
        {
            failures.Add("Branding:FooterText and Branding:FooterUrl must both be set, for a footer link, or both be empty, for none.");
        }

        if (options.FooterUrl.Length > 0
            && (!Uri.TryCreate(options.FooterUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0))
        {
            failures.Add("Branding:FooterUrl must be an absolute https address, without a user name or password.");
        }

        foreach (var (setting, examples) in new[] { ("DataExamples", options.DataExamples), ("DocumentExamples", options.DocumentExamples) })
        {
            if (examples is not null && examples.Any(example => string.IsNullOrWhiteSpace(example) || example.Length > 200))
            {
                failures.Add($"Each of Branding:{setting} must be a question of 1 to 200 characters.");
            }
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}

internal static class BrandingRegistration
{
    public static void AddBranding(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<BrandingOptions>()
            .Bind(builder.Configuration.GetSection(BrandingOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<BrandingOptions>, BrandingValidation>();
    }
}

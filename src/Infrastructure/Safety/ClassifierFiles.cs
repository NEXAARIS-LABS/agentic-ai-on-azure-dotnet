using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace AgenticAi.Infrastructure.Safety;

/// <summary>
/// Stops the API at start-up if the classifier's files are missing or their checksums don't match, so it never runs
/// with a model other than the one measured. See decision 22.
/// </summary>
internal sealed class ClassifierFiles : IValidateOptions<ContentSafetyOptions>
{
    private const string Remedy =
        "Start the app with the AppHost, which downloads the classifier (about 705 MB) and checks it, or set ContentSafety:Provider to Off.";

    public ValidateOptionsResult Validate(string? name, ContentSafetyOptions options)
    {
        if (options.Provider is not ContentSafetyProvider.Local || options.Classifier.Directory is not { Length: > 0 } directory)
        {
            return ValidateOptionsResult.Skip;
        }

        var failures = new[]
            {
                Check(Path.Combine(directory, options.Classifier.ModelPath), options.Classifier.ModelSha256),
                Check(Path.Combine(directory, options.Classifier.TokenizerPath), options.Classifier.TokenizerSha256),
            }
            .OfType<string>()
            .ToList();
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal static string? Check(string path, string sha256)
    {
        if (!File.Exists(path))
        {
            return $"The prompt-injection classifier's file {Path.GetFileName(path)} isn't in {Path.GetDirectoryName(path)}. {Remedy}";
        }

        return Sha256(path).Equals(sha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The prompt-injection classifier's file {Path.GetFileName(path)} in {Path.GetDirectoryName(path)} doesn't have the expected checksum. Delete it and start again. {Remedy}";
    }

    internal static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}

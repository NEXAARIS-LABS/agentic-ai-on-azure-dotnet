using System.Security.Cryptography;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgenticAi.AppHost;

/// <summary>One file of the classifier, with the size and checksum it must have.</summary>
internal sealed record ClassifierFile(string Path, string Sha256, long Bytes);

/// <summary>
/// The prompt-injection classifier that the local guard runs: one revision of a Hugging Face repository, pinned with
/// each file's checksum in appsettings.json. It is downloaded the first time the API starts with the local guard, to
/// the user's local application data, and never committed. See decision 22.
/// </summary>
internal sealed record Classifier(string Repository, string Revision, IReadOnlyList<ClassifierFile> Files, string? Directory = null)
{
    public static Classifier Read(IConfiguration configuration) =>
        configuration.GetSection("Classifier").Get<Classifier>()
            ?? throw new InvalidOperationException("appsettings.json has no Classifier section.");

    /// <summary>Classifier:Directory if set, as CI sets it to a cached folder, otherwise one folder per revision.</summary>
    public string Folder => Directory ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "agentic-ai-on-azure-dotnet",
        "models",
        Repository.Replace('/', '-'),
        Revision);

    public long TotalBytes => Files.Sum(file => file.Bytes);

    /// <summary>Megabytes of 2^20 bytes, rounded up: the model is 705.</summary>
    public static long Megabytes(long bytes) => (bytes + (1 << 20) - 1) >> 20;

    public ClassifierFile File(string extension) => Files.Single(file => file.Path.EndsWith(extension, StringComparison.Ordinal));

    /// <summary>Downloads any file that is missing or the wrong size, and checks each download's checksum.</summary>
    public async Task EnsureAsync(HttpClient http, ILogger logger, CancellationToken cancellationToken)
    {
        foreach (var file in Files)
        {
            var path = System.IO.Path.Combine(Folder, file.Path);
            if (new FileInfo(path) is { Exists: true } existing && existing.Length == file.Bytes)
            {
                continue;
            }

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var url = new Uri($"https://huggingface.co/{Repository}/resolve/{Revision}/{file.Path}");
            logger.Downloading(file.Path, Megabytes(file.Bytes), url);
            await DownloadAsync(http, url, path, file, logger, cancellationToken);
        }
    }

    private static async Task DownloadAsync(
        HttpClient http, Uri url, string path, ClassifierFile file, ILogger logger, CancellationToken cancellationToken)
    {
        var partial = path + ".part";
        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = System.IO.File.Create(partial);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long written = 0;
            var reported = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
                var percent = (int)(100 * written / Math.Max(1, file.Bytes));
                if (percent >= reported + 10)
                {
                    reported = percent / 10 * 10;
                    logger.Progress(file.Path, reported);
                }
            }

            var sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (written != file.Bytes || !sha256.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                target.Close();
                System.IO.File.Delete(partial);
                throw new InvalidDataException(
                    $"The download of {file.Path} from {url} doesn't match the size and checksum in appsettings.json, so it was deleted.");
            }
        }

        System.IO.File.Move(partial, path, overwrite: true);
    }
}

internal static class ClassifierResource
{
    /// <summary>
    /// Downloads the classifier before the API starts, and passes the API where it is and the checksums it must have.
    /// The API checks them again at start-up and refuses to start without the files. See decision 22.
    /// </summary>
    public static IResourceBuilder<T> WithClassifier<T>(this IResourceBuilder<T> builder, Classifier classifier)
        where T : IResourceWithEnvironment
    {
        var model = classifier.File(".onnx");
        var tokenizer = classifier.File("tokenizer.json");
        return builder
            .WithEnvironment("ContentSafety__Classifier__Directory", classifier.Folder)
            .WithEnvironment("ContentSafety__Classifier__ModelPath", model.Path)
            .WithEnvironment("ContentSafety__Classifier__ModelSha256", model.Sha256)
            .WithEnvironment("ContentSafety__Classifier__TokenizerPath", tokenizer.Path)
            .WithEnvironment("ContentSafety__Classifier__TokenizerSha256", tokenizer.Sha256)
            .OnBeforeResourceStarted(async (resource, started, cancellationToken) =>
            {
                var logger = started.Services.GetRequiredService<ResourceLoggerService>().GetLogger(resource);
                using var http = new HttpClient { Timeout = TimeSpan.FromHours(1) };
                try
                {
                    await classifier.EnsureAsync(http, logger, cancellationToken);
                }
                catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or IOException)
                {
                    logger.DownloadFailed(exception, Classifier.Megabytes(classifier.TotalBytes), classifier.Folder);
                }
            });
    }
}

internal static partial class ClassifierLog
{
    [LoggerMessage(LogLevel.Information, "Downloading the prompt-injection classifier's {File} ({Megabytes} MB) from {Url}")]
    public static partial void Downloading(this ILogger logger, string file, long megabytes, Uri url);

    [LoggerMessage(LogLevel.Information, "{File}: {Percent}%")]
    public static partial void Progress(this ILogger logger, string file, int percent);

    [LoggerMessage(
        LogLevel.Error,
        "The prompt-injection classifier ({Megabytes} MB) couldn't be downloaded to {Folder}. The API will refuse to start with the local guard. Check the connection and restart the API, or set ContentSafety:Provider to Off.")]
    public static partial void DownloadFailed(this ILogger logger, Exception exception, long megabytes, string folder);
}

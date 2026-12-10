using System.Globalization;
using System.Text.RegularExpressions;

namespace AgenticAi.ArchitectureTests;

/// <summary>
/// The web app keeps users' tokens in its memory and its data-protection keys inside its container, so it must run as
/// one replica until both are shared. What scaling out needs is issue 70.
/// </summary>
public sealed partial class ScalingTests
{
    [Fact]
    public void The_web_app_runs_as_one_replica_until_its_tokens_and_keys_are_shared()
    {
        var web = WebApp().Match(File.ReadAllText(Path.Combine(Repository.Root, "infra", "terraform", "apps.tf")));
        Assert.True(web.Success, "The web app's max_replicas in infra/terraform/apps.tf must be a number, so that this test can read it.");
        var replicas = int.Parse(web.Groups["replicas"].Value, CultureInfo.InvariantCulture);

        var webCode = string.Concat(Directory.EnumerateFiles(Path.Combine(Repository.Root, "src", "Web"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText));
        var tokensInMemory = webCode.Contains("AddInMemoryTokenCaches(", StringComparison.Ordinal);
        var keysShared = webCode.Contains("PersistKeysTo", StringComparison.Ordinal);

        Assert.True(
            replicas == 1 || (!tokensInMemory && keysShared),
            $"The web app may run {replicas} replicas only with a shared token cache and a shared data-protection key ring. " +
            $"Token cache in memory: {tokensInMemory}. Key ring persisted: {keysShared}. See issue 70.");
    }

    // The web app's entry in apps.tf, up to its max_replicas.
    [GeneratedRegex("""\(local\.app_names\["web"\]\)\s*=\s*\{[^{}]*?max_replicas\s*=\s*(?<replicas>\d+)\s*$""", RegexOptions.Multiline)]
    private static partial Regex WebApp();
}

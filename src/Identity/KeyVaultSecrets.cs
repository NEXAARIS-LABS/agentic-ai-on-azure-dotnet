using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AgenticAi.Identity;

public static class KeyVaultSecrets
{
    /// <summary>The setting that turns Key Vault on. Locally it is unset, and secrets come from user-secrets.</summary>
    public const string VaultUriSetting = "KeyVault:Uri";

    /// <summary>
    /// Adds the secrets in Key Vault to the configuration, only when <see cref="VaultUriSetting"/> is set. A secret
    /// named Auth--ClientSecret becomes Auth:ClientSecret. The service signs in with its managed identity.
    /// </summary>
    /// <returns>True if Key Vault was added.</returns>
    public static bool AddKeyVaultSecretsIfConfigured(this IHostApplicationBuilder builder)
    {
        if (builder.Configuration[VaultUriSetting] is not { Length: > 0 } uri)
        {
            return false;
        }

        builder.Configuration.AddAzureKeyVaultSecrets(
            "keyvault",
            settings =>
            {
                settings.VaultUri = new Uri(uri);
                settings.Credential = new DefaultAzureCredential(
                    new DefaultAzureCredentialOptions { ManagedIdentityClientId = builder.Configuration["Auth:ManagedIdentityClientId"] });
            });
        return true;
    }
}

using System.ComponentModel.DataAnnotations;

namespace AgenticAi.DatabaseMigrator;

/// <summary>How the migrator signs in to SQL, the passwords or identity it needs, and the optional attack data.</summary>
internal sealed class MigrationOptions : IValidatableObject
{
    public const string Section = "Migration";

    /// <summary>
    /// SQL logins with generated passwords, locally, or Microsoft Entra ID, in Azure, where the server accepts nothing
    /// else.
    /// </summary>
    public SqlSignIn SignIn { get; set; } = SqlSignIn.Logins;

    /// <summary>For the login that owns the database and runs the scripts. Logins only.</summary>
    public string MigratorPassword { get; set; } = "";

    /// <summary>For Data API builder's login, which can only read the views. Logins only.</summary>
    public string ReaderPassword { get; set; } = "";

    /// <summary>The database user name for Data API builder's managed identity, such as its resource name. Entra ID only.</summary>
    public string ReaderName { get; set; } = "";

    /// <summary>The client id of Data API builder's managed identity. Entra ID only.</summary>
    public string ReaderClientId { get; set; } = "";

    /// <summary>Adds the customers and tickets whose text hides instructions to the assistant, for the attack runs.</summary>
    public bool AttackData { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Enum.IsDefined(SignIn))
        {
            yield return new ValidationResult("Migration:SignIn must be Logins or Entra.", [nameof(SignIn)]);
            yield break;
        }

        if (SignIn is SqlSignIn.Logins)
        {
            if (string.IsNullOrEmpty(MigratorPassword) || string.IsNullOrEmpty(ReaderPassword))
            {
                yield return new ValidationResult(
                    "With SQL logins the migrator needs Migration:MigratorPassword and Migration:ReaderPassword.",
                    [nameof(MigratorPassword), nameof(ReaderPassword)]);
            }

            yield break;
        }

        if (string.IsNullOrWhiteSpace(ReaderName) || ReaderName.Length > 128)
        {
            yield return new ValidationResult("With Entra ID the migrator needs Migration:ReaderName, at most 128 characters.", [nameof(ReaderName)]);
        }

        if (!Guid.TryParse(ReaderClientId, out _))
        {
            yield return new ValidationResult("With Entra ID the migrator needs Migration:ReaderClientId, a GUID.", [nameof(ReaderClientId)]);
        }
    }
}

/// <summary>How the migrator signs in to SQL.</summary>
internal enum SqlSignIn
{
    /// <summary>SQL logins, which the migrator creates as the server administrator. Locally.</summary>
    Logins,

    /// <summary>
    /// The migrator's managed identity, which is the server's Microsoft Entra administrator, named in the connection
    /// string. In Azure.
    /// </summary>
    Entra,
}

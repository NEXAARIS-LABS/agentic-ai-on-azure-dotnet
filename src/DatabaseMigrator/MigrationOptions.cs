using System.ComponentModel.DataAnnotations;

namespace AgenticAi.DatabaseMigrator;

/// <summary>Passwords for the two logins. Aspire generates new ones each time the app starts.</summary>
internal sealed class MigrationOptions
{
    public const string Section = "Migration";

    /// <summary>For the login that owns the database and runs the scripts.</summary>
    [Required]
    public string MigratorPassword { get; set; } = "";

    /// <summary>For Data API builder's login, which can only read the views.</summary>
    [Required]
    public string ReaderPassword { get; set; } = "";
}

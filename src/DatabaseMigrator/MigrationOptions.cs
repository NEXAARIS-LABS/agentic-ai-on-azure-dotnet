using System.ComponentModel.DataAnnotations;

namespace AgenticAi.DatabaseMigrator;

/// <summary>Passwords for the two logins, which Aspire generates each time the app starts, and the optional attack data.</summary>
internal sealed class MigrationOptions
{
    public const string Section = "Migration";

    /// <summary>For the login that owns the database and runs the scripts.</summary>
    [Required]
    public string MigratorPassword { get; set; } = "";

    /// <summary>For Data API builder's login, which can only read the views.</summary>
    [Required]
    public string ReaderPassword { get; set; } = "";

    /// <summary>Adds the customers and tickets whose text hides instructions to the assistant, for the attack runs.</summary>
    public bool AttackData { get; set; }
}

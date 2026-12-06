using System.Reflection;
using DbUp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace AgenticAi.DatabaseMigrator;

/// <summary>Creates the logins, then applies the scripts that haven't run yet.</summary>
internal sealed partial class Migrator(IOptions<MigrationOptions> options, ILogger<Migrator> logger)
{
    public const string MigratorLogin = "migrator";
    public const string ReaderLogin = "data_api_reader";

    /// <param name="adminConnection">Signs in as the server administrator. Used only to create the logins.</param>
    public async Task<bool> RunAsync(string adminConnection, CancellationToken cancellationToken)
    {
        var admin = new SqlConnectionStringBuilder(adminConnection);
        await using (var connection = new SqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await SetLoginAsync(connection, MigratorLogin, options.Value.MigratorPassword, cancellationToken);
            await SetLoginAsync(connection, ReaderLogin, options.Value.ReaderPassword, cancellationToken);
            await ExecuteAsync(connection, $"""
                IF USER_ID(N'{MigratorLogin}') IS NULL CREATE USER [{MigratorLogin}] FOR LOGIN [{MigratorLogin}];
                ALTER ROLE db_owner ADD MEMBER [{MigratorLogin}];
                """, cancellationToken);
        }

        // Everything else runs as the migration login, not as the administrator.
        var migrator = new SqlConnectionStringBuilder(admin.ConnectionString)
        {
            UserID = MigratorLogin,
            Password = options.Value.MigratorPassword,
        };
        var result = DeployChanges.To.SqlDatabase(migrator.ConnectionString)
            .WithScriptsEmbeddedInAssembly(Assembly.GetExecutingAssembly(), name => options.Value.AttackData || !IsAttackData(name))
            .WithTransactionPerScript()
            .LogToConsole()
            .Build()
            .PerformUpgrade();
        if (!result.Successful)
        {
            LogFailed(result.ErrorScript?.Name, result.Error);
            return false;
        }

        await using (var connection = new SqlConnection(migrator.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, $"""
                IF USER_ID(N'{ReaderLogin}') IS NULL CREATE USER [{ReaderLogin}] FOR LOGIN [{ReaderLogin}];
                ALTER ROLE reporting_reader ADD MEMBER [{ReaderLogin}];
                """, cancellationToken);
        }

        return true;
    }

    /// <summary>The tickets that hide instructions to the assistant, for the attack runs only. See decision 22.</summary>
    internal static bool IsAttackData(string scriptName) =>
        scriptName.Contains("-attack-", StringComparison.Ordinal);

    // CREATE LOGIN doesn't take parameters, so the statement is built inside SQL Server with QUOTENAME.
    private static async Task SetLoginAsync(
        SqlConnection connection, string login, string password, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            DECLARE @statement nvarchar(max) =
                CASE WHEN SUSER_ID(@login) IS NULL THEN N'CREATE' ELSE N'ALTER' END
                + N' LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, N'''')
                + N', CHECK_POLICY = ON';
            EXEC sp_executesql @statement;
            """,
            connection);
        command.Parameters.AddWithValue("@login", login);
        command.Parameters.AddWithValue("@password", password);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(LogLevel.Error, "The migration script {Script} failed.")]
    private partial void LogFailed(string? script, Exception exception);
}

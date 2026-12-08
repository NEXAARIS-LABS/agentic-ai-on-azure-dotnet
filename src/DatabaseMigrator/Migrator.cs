using System.Reflection;
using DbUp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace AgenticAi.DatabaseMigrator;

/// <summary>
/// Applies the scripts that haven't run yet, and makes Data API builder a user that can only read the views. Locally it
/// creates SQL logins first. In Azure it signs in as the server's Microsoft Entra administrator, its own managed
/// identity, and makes Data API builder's managed identity a contained user, with no login and no password.
/// </summary>
internal sealed partial class Migrator(IOptions<MigrationOptions> options, ILogger<Migrator> logger)
{
    public const string MigratorLogin = "migrator";
    public const string ReaderLogin = "data_api_reader";

    /// <param name="adminConnection">
    /// Signs in as the server administrator: with SQL logins, only to create the logins; with Entra ID, for everything.
    /// </param>
    public Task<bool> RunAsync(string adminConnection, CancellationToken cancellationToken) =>
        options.Value.SignIn is SqlSignIn.Entra
            ? RunWithEntraAsync(adminConnection, cancellationToken)
            : RunWithLoginsAsync(adminConnection, cancellationToken);

    private async Task<bool> RunWithEntraAsync(string adminConnection, CancellationToken cancellationToken)
    {
        // A connection string without Entra sign-in would fail against the server anyway, but with a less clear error.
        if (new SqlConnectionStringBuilder(adminConnection).Authentication is SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword)
        {
            throw new InvalidOperationException(
                "With Entra ID the connection string must sign in with Microsoft Entra, such as Authentication=Active Directory Managed Identity.");
        }

        if (!Upgrade(adminConnection))
        {
            return false;
        }

        await using var connection = new SqlConnection(adminConnection);
        await connection.OpenAsync(cancellationToken);
        foreach (var statement in await ReaderUserStatementsAsync(connection, options.Value.ReaderName, options.Value.ReaderClientId, cancellationToken))
        {
            await ExecuteAsync(connection, statement, cancellationToken);
        }

        return true;
    }

    /// <summary>
    /// The statements that make Data API builder's managed identity a contained user in the reporting_reader role. The
    /// user is created from the identity's client id, as a security identifier, so the server needs no permission to
    /// look the identity up in Microsoft Entra ID. A user of that name with another identifier, left from an identity
    /// that has since been replaced, or that isn't a Microsoft Entra user, is dropped first: a SQL user with the same
    /// identifier can't sign in with the identity. SQL Server builds the statements, quoting the name with QUOTENAME,
    /// because CREATE USER doesn't take parameters.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> ReaderUserStatementsAsync(
        SqlConnection connection, string name, string clientId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            DECLARE @sid varbinary(16) = CAST(@clientId AS varbinary(16));
            DECLARE @existing varbinary(85), @type char(1);
            SELECT @existing = sid, @type = type FROM sys.database_principals WHERE name = @name;
            DECLARE @replace bit = CASE WHEN @existing IS NULL OR @existing <> @sid OR @type <> 'E' THEN 1 ELSE 0 END;
            SELECT statement FROM (VALUES
                (1, CASE WHEN @existing IS NOT NULL AND @replace = 1 THEN N'DROP USER ' + QUOTENAME(@name) END),
                (2, CASE WHEN @replace = 1 THEN N'CREATE USER ' + QUOTENAME(@name) + N' WITH SID = ' + CONVERT(nvarchar(max), @sid, 1) + N', TYPE = E' END),
                (3, N'ALTER ROLE reporting_reader ADD MEMBER ' + QUOTENAME(@name))
            ) AS steps (step, statement)
            WHERE statement IS NOT NULL
            ORDER BY step;
            """,
            connection);
        command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = name;
        command.Parameters.Add("@clientId", System.Data.SqlDbType.UniqueIdentifier).Value = Guid.Parse(clientId);

        var statements = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            statements.Add(reader.GetString(0));
        }

        return statements;
    }

    private async Task<bool> RunWithLoginsAsync(string adminConnection, CancellationToken cancellationToken)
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
        if (!Upgrade(migrator.ConnectionString))
        {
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

    private bool Upgrade(string connectionString)
    {
        var result = DeployChanges.To.SqlDatabase(connectionString)
            .WithScriptsEmbeddedInAssembly(Assembly.GetExecutingAssembly(), name => options.Value.AttackData || !IsAttackData(name))
            .WithTransactionPerScript()
            .LogToConsole()
            .Build()
            .PerformUpgrade();
        if (!result.Successful)
        {
            LogFailed(result.ErrorScript?.Name, result.Error);
        }

        return result.Successful;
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

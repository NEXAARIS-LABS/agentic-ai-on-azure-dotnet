extern alias MigratorApp;

using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using MigratorApp::AgenticAi.DatabaseMigrator;

namespace AgenticAi.DataTests;

/// <summary>
/// The migrator's Microsoft Entra path, as in Azure, where the server accepts only Entra sign-in. SQL Server in a
/// container has no Entra ID, so these tests check the statements it builds, without running them, and Azure proves
/// that they run.
/// </summary>
[Collection<DataChain>]
public class EntraMigrationTests(DataApp data)
{
    private const string ClientId = "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // SQL Server stores a uniqueidentifier with its first three groups byte-reversed, as .NET's Guid.ToByteArray does.
    private static string Sid(string clientId) => "0x" + Convert.ToHexString(Guid.Parse(clientId).ToByteArray());

    [Fact]
    public async Task Creates_the_identity_as_a_contained_user_from_its_client_id_and_makes_it_a_reader()
    {
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);

        var statements = await Migrator.ReaderUserStatementsAsync(connection, "id-dab", ClientId, Cancellation);

        Assert.Equal(
            [$"CREATE USER [id-dab] WITH SID = {Sid(ClientId)}, TYPE = E", "ALTER ROLE reporting_reader ADD MEMBER [id-dab]"],
            statements);
    }

    [Fact]
    public async Task Quotes_the_name_so_it_cannot_end_the_statement()
    {
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);

        var statements = await Migrator.ReaderUserStatementsAsync(connection, "id]; DROP TABLE x; --", ClientId, Cancellation);

        Assert.Equal("ALTER ROLE reporting_reader ADD MEMBER [id]]; DROP TABLE x; --]", statements[^1]);
    }

    [Fact]
    public async Task Replaces_a_user_of_that_name_with_another_identifier()
    {
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);

        // The local reader's user has the SID of its SQL login.
        var statements = await Migrator.ReaderUserStatementsAsync(connection, "data_api_reader", ClientId, Cancellation);

        Assert.Equal(
            ["DROP USER [data_api_reader]", $"CREATE USER [data_api_reader] WITH SID = {Sid(ClientId)}, TYPE = E", "ALTER ROLE reporting_reader ADD MEMBER [data_api_reader]"],
            statements);
    }

    [Fact]
    public async Task Replaces_a_sql_user_even_if_it_has_the_identifier()
    {
        // A login with the client id as its SID gives a SQL user with the same SID, which can't sign in with the identity.
        var name = $"sql-{Guid.NewGuid():n}";
        var clientId = Guid.NewGuid().ToString();
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);
        await ExecuteAsync(connection, $"CREATE LOGIN [{name}] WITH PASSWORD = '{Guid.NewGuid():n}Aa1!', SID = {Sid(clientId)}; CREATE USER [{name}] FOR LOGIN [{name}];");
        try
        {
            var statements = await Migrator.ReaderUserStatementsAsync(connection, name, clientId, Cancellation);

            Assert.Equal(
                [$"DROP USER [{name}]", $"CREATE USER [{name}] WITH SID = {Sid(clientId)}, TYPE = E", $"ALTER ROLE reporting_reader ADD MEMBER [{name}]"],
                statements);
        }
        finally
        {
            await ExecuteAsync(connection, $"DROP USER [{name}]; DROP LOGIN [{name}];");
        }
    }

    [Fact]
    public async Task Keeps_an_entra_user_that_already_has_the_identifier_and_only_makes_sure_of_the_role()
    {
        var name = $"entra-{Guid.NewGuid():n}";
        var clientId = Guid.NewGuid().ToString();
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);
        await ExecuteAsync(connection, $"CREATE USER [{name}] WITH SID = {Sid(clientId)}, TYPE = E;");
        try
        {
            var statements = await Migrator.ReaderUserStatementsAsync(connection, name, clientId, Cancellation);

            Assert.Equal([$"ALTER ROLE reporting_reader ADD MEMBER [{name}]"], statements);
        }
        finally
        {
            await ExecuteAsync(connection, $"DROP USER [{name}];");
        }
    }

    [Fact]
    public async Task Accepts_the_client_id_in_braces()
    {
        await using var connection = await data.OpenAsAdministratorAsync(Cancellation);

        var statements = await Migrator.ReaderUserStatementsAsync(connection, "id-dab", $"{{{ClientId}}}", Cancellation);

        Assert.Equal($"CREATE USER [id-dab] WITH SID = {Sid(ClientId)}, TYPE = E", statements[0]);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}

/// <summary>What the migrator needs for each way of signing in. Needs no database.</summary>
public class MigrationOptionsTests
{
    [Theory]
    [InlineData("Logins", "a", "b", "", "", true)]
    [InlineData("Logins", "", "b", "", "", false)]
    [InlineData("Entra", "", "", "id-dab", "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0", true)]
    [InlineData("Entra", "", "", "", "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0", false)]
    [InlineData("Entra", "", "", "id-dab", "not-a-guid", false)]
    [InlineData("Entra", "", "", "id-dab", "{0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0}", true)]
    [InlineData("2", "", "", "id-dab", "0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0", false)]
    public void Needs_passwords_for_logins_and_the_identity_for_entra(
        string signIn, string migratorPassword, string readerPassword, string readerName, string readerClientId, bool valid)
    {
        var options = new MigrationOptions
        {
            SignIn = Enum.Parse<SqlSignIn>(signIn),
            MigratorPassword = migratorPassword,
            ReaderPassword = readerPassword,
            ReaderName = readerName,
            ReaderClientId = readerClientId,
        };

        Assert.Equal(valid, Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true));
    }
}

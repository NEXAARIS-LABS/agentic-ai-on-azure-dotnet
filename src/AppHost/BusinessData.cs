using Aspire.Hosting.Dotnet;

namespace AgenticAi.AppHost;

internal static class BusinessData
{
    // The newest stable release. The toolkit package defaults to an older one.
    private const string DataApiBuilderVersion = "2.1.7";

    /// <summary>
    /// SQL Server, the migrator that creates and seeds the database, Data API builder in front of it, and the MCP
    /// server that the chat calls. The database is new each time the app starts, so no password is kept.
    /// </summary>
    /// <param name="signIn">Whether Data API builder and the MCP server require tokens, and from where.</param>
    /// <param name="attacks">Adds the tickets that hide instructions to the assistant, for the attack runs.</param>
    public static IResourceBuilder<DotnetProjectResource> AddBusinessData(
        this IDistributedApplicationBuilder builder, SignIn signIn, bool attacks = false)
    {
        var migratorPassword = AddPassword(builder, "migrator-password");
        var readerPassword = AddPassword(builder, "reader-password");

        var sql = builder.AddSqlServer("sql");
        var database = sql.AddDatabase("business");

        var migrator = builder.AddDotnetProject("migrator", "../DatabaseMigrator/DatabaseMigrator.csproj")
            .WithReference(database)
            .WaitFor(database)
            .WithEnvironment("Migration__MigratorPassword", migratorPassword)
            .WithEnvironment("Migration__ReaderPassword", readerPassword);
        if (attacks)
        {
            migrator.WithEnvironment("Migration__AttackData", "true");
        }

        // Data API builder signs in with the login that can only read the views.
        var endpoint = sql.Resource.PrimaryEndpoint;
        var dab = builder.AddDataAPIBuilder("dab", Path.Combine(builder.AppHostDirectory, signIn.DabConfigFile))
            .WithImageTag(DataApiBuilderVersion)
            .WithEnvironment("DAB_CONNECTION_STRING", ReferenceExpression.Create(
                $"Server={endpoint.Property(EndpointProperty.Host)},{endpoint.Property(EndpointProperty.Port)};Database=business;User ID=data_api_reader;Password={readerPassword};TrustServerCertificate=true"))
            .WaitForCompletion(migrator);
        signIn.ConfigureDab(dab);

        var mcp = builder.AddDotnetProject("mcp", "../McpServer/McpServer.csproj")
            .WithHttpHealthCheck("/health")
            .WithReference(dab.GetEndpoint("http"))
            .WaitFor(dab);
        signIn.Configure(mcp, "mcp", "dab");
        return mcp;
    }

    // Letters and digits only, so the password needs no escaping in a connection string. SQL Server's password
    // policy needs three kinds of character.
    private static IResourceBuilder<ParameterResource> AddPassword(IDistributedApplicationBuilder builder, string name) =>
        builder.AddParameter(
            name,
            new GenerateParameterDefault { MinLength = 24, Special = false, MinLower = 2, MinUpper = 2, MinNumeric = 2 },
            secret: true);
}

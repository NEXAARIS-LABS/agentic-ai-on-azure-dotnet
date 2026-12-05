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
    public static IResourceBuilder<DotnetProjectResource> AddBusinessData(this IDistributedApplicationBuilder builder)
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

        // Data API builder signs in with the login that can only read the views.
        var endpoint = sql.Resource.PrimaryEndpoint;
        var dab = builder.AddDataAPIBuilder("dab", Path.Combine(builder.AppHostDirectory, "dab-config.json"))
            .WithImageTag(DataApiBuilderVersion)
            .WithEnvironment("DAB_CONNECTION_STRING", ReferenceExpression.Create(
                $"Server={endpoint.Property(EndpointProperty.Host)},{endpoint.Property(EndpointProperty.Port)};Database=business;User ID=data_api_reader;Password={readerPassword};TrustServerCertificate=true"))
            // Data API builder 2.1.7 won't start if a variable that its configuration reads is missing. Aspire sets
            // this one only when it has an OTLP key, which it doesn't on a CI runner, so default it to no headers.
            .WithEnvironment(context => context.EnvironmentVariables.TryAdd("OTEL_EXPORTER_OTLP_HEADERS", ""))
            .WaitForCompletion(migrator);

        return builder.AddDotnetProject("mcp", "../McpServer/McpServer.csproj")
            .WithHttpHealthCheck("/health")
            .WithReference(dab.GetEndpoint("http"))
            .WaitFor(dab);
    }

    // Letters and digits only, so the password needs no escaping in a connection string. SQL Server's password
    // policy needs three kinds of character.
    private static IResourceBuilder<ParameterResource> AddPassword(IDistributedApplicationBuilder builder, string name) =>
        builder.AddParameter(
            name,
            new GenerateParameterDefault { MinLength = 24, Special = false, MinLower = 2, MinUpper = 2, MinNumeric = 2 },
            secret: true);
}

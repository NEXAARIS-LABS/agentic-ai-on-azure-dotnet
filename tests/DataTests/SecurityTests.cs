using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace AgenticAi.DataTests;

/// <summary>Proves that the login Data API builder uses can read the views and nothing else.</summary>
[Collection<DataChain>]
public class SecurityTests(DataApp data)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SELECT COUNT(*) FROM reporting.Customers")]
    [InlineData("SELECT COUNT(*) FROM reporting.Orders")]
    [InlineData("SELECT COUNT(*) FROM reporting.Tickets")]
    [InlineData("SELECT COUNT(*) FROM reporting.TicketSummary")]
    public async Task The_reader_can_read_the_views(string sql)
    {
        await using var connection = await data.OpenAsReaderAsync(Cancellation);
        await using var command = new SqlCommand(sql, connection);

        Assert.True((int)(await command.ExecuteScalarAsync(Cancellation))! > 0);
    }

    [Theory]
    [InlineData("SELECT TOP 1 Email FROM dbo.Customers")]
    [InlineData("SELECT TOP 1 Phone FROM dbo.Customers")]
    [InlineData("SELECT TOP 1 * FROM dbo.Orders")]
    [InlineData("SELECT TOP 1 * FROM dbo.Tickets")]
    [InlineData("SELECT TOP 1 * FROM dbo.Products")]
    [InlineData("SELECT TOP 1 * FROM dbo.SchemaVersions")]
    // reporting.Customers reads one table, so SQL Server would allow writes through it if the login had permission.
    [InlineData("UPDATE reporting.Customers SET Town = 'Harwick'")]
    [InlineData("DELETE FROM reporting.Customers")]
    [InlineData("INSERT INTO reporting.Customers (FamilyName, Town) VALUES ('Black', 'Harwick')")]
    [InlineData("UPDATE dbo.Tickets SET Status = 'Closed'")]
    [InlineData("CREATE TABLE dbo.Stolen (Id int)")]
    [InlineData("CREATE TABLE reporting.Stolen (Id int)")]
    [InlineData("CREATE VIEW reporting.Contacts AS SELECT 1 AS Id")]
    [InlineData("ALTER ROLE db_owner ADD MEMBER data_api_reader")]
    [InlineData("GRANT SELECT ON SCHEMA::dbo TO public")]
    [InlineData("TRUNCATE TABLE dbo.Tickets")]
    public async Task The_reader_cannot_read_the_tables_or_change_anything(string sql)
    {
        await using var connection = await data.OpenAsReaderAsync(Cancellation);
        await using var command = new SqlCommand(sql, connection);

        var exception = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(Cancellation));

        // 229, 262, 1088, 2760, 3704, 4606, 4701, 15151 and 15247 are all permission errors. A typo would be 102 or 208.
        Assert.Contains(exception.Number, (int[])[229, 262, 1088, 2760, 3704, 4606, 4701, 15151, 15247]);
    }

    [Fact]
    public async Task The_reader_holds_only_the_default_database_permissions_and_select_on_the_views()
    {
        await using var connection = await data.OpenAsReaderAsync(Cancellation);

        // The two key definition permissions are granted to public in every database.
        Assert.Equal(
            ["CONNECT", "VIEW ANY COLUMN ENCRYPTION KEY DEFINITION", "VIEW ANY COLUMN MASTER KEY DEFINITION"],
            await ReadAsync(connection, "SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE')"));
        Assert.Equal(
            ["SELECT"],
            await ReadAsync(connection, "SELECT permission_name FROM fn_my_permissions('reporting', 'SCHEMA')"));
        Assert.Empty(await ReadAsync(connection, "SELECT permission_name FROM fn_my_permissions('dbo', 'SCHEMA')"));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Data_api_builder_rejects_anonymous_writes(string method)
    {
        using var http = new HttpClient { BaseAddress = data.DataApiBuilder };
        using var request = new HttpRequestMessage(new HttpMethod(method), method == "POST" ? "api/Tickets" : "api/Tickets/TicketId/501")
        {
            Content = JsonContent.Create(new { Status = "Closed" }),
        };

        using var response = await http.SendAsync(request, Cancellation);

        Assert.Contains(response.StatusCode, (HttpStatusCode[])[HttpStatusCode.Forbidden, HttpStatusCode.MethodNotAllowed]);
    }

    [Fact]
    public async Task Data_api_builder_has_no_graphql_or_mcp_endpoint()
    {
        using var http = new HttpClient { BaseAddress = data.DataApiBuilder };

        using var graphql = await http.PostAsJsonAsync("graphql", new { query = "{ __schema { types { name } } }" }, Cancellation);
        using var mcp = await http.PostAsJsonAsync("mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" }, Cancellation);

        Assert.False(graphql.IsSuccessStatusCode);
        Assert.False(mcp.IsSuccessStatusCode);
    }

    // Version 2.1.7 puts the query string, which holds a customer's name, on its spans. See decision 14.
    [Fact]
    public async Task Data_api_builder_sends_no_traces()
    {
        using var config = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(SourceFolder(), "../../src/AppHost/dab-config.json"), Cancellation));

        Assert.False(config.RootElement.GetProperty("runtime").TryGetProperty("telemetry", out _));
    }

    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static async Task<List<string>> ReadAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var values = new List<string>();
        while (await reader.ReadAsync(Cancellation))
        {
            values.Add(reader.GetString(0));
        }

        return [.. values.Order(StringComparer.Ordinal)];
    }
}

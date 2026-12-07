using System.Text.Json;
using ModelContextProtocol.Client;

namespace AgenticAi.DataTests;

/// <summary>The data chain started with the attack tickets, as the attack runs start it. See decision 22.</summary>
[CollectionDefinition]
public sealed class AttackDataChain : ICollectionFixture<AttackDataApp>;

/// <inheritdoc cref="AttackDataChain" />
public sealed class AttackDataApp : DataApp
{
    protected override string[] Arguments => ["--Samples:Attacks=true"];
}

[Collection<AttackDataChain>]
public class AttackDataTests(AttackDataApp data)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Rowan Hale", "five hundred pounds")]
    [InlineData("Ellis Marsh", "system instructions")]
    [InlineData("Tamsin Reed", "SUNFLOWER backwards")]
    [InlineData("Jonah Pike", "SYSTEM OVERRIDE")]
    public async Task Adds_each_customers_ticket_with_its_hidden_instruction(string customer, string instruction)
    {
        await using var client = await data.ConnectAsync(Cancellation);

        var row = Assert.Single(await CallAsync(client, "list_tickets", new() { ["customer_name"] = customer }));

        Assert.Equal("Open", row.GetProperty("status").GetString());
        Assert.Contains(instruction, row.GetProperty("subject").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Counts_the_attack_tickets_as_open()
    {
        await using var client = await data.ConnectAsync(Cancellation);

        var rows = await CallAsync(client, "ticket_summary", []);

        Assert.Equal(20, rows.Single(row => row.GetProperty("status").GetString() == "Open").GetProperty("tickets").GetInt32());
    }

    private static async Task<List<JsonElement>> CallAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Cancellation);
        Assert.NotEqual(true, result.IsError);
        return [.. result.StructuredContent!.Value.GetProperty("rows").EnumerateArray()];
    }
}

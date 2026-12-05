using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AgenticAi.Application.BusinessData;

namespace AgenticAi.Infrastructure.BusinessData;

/// <summary>Reads the views through Data API builder's REST API. It never connects to the database itself.</summary>
internal sealed class DataApiBuilderClient(HttpClient http) : IBusinessData
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<Rows<Customer>> FindCustomersAsync(string name, int limit, CancellationToken cancellationToken) =>
        GetAsync<Customer>(
            "Customers", $"Name eq {Literal(name)} or FamilyName eq {Literal(name)}", "Name", limit, cancellationToken);

    public Task<Rows<Order>> ListOrdersAsync(string customerName, int limit, CancellationToken cancellationToken) =>
        GetAsync<Order>("Orders", $"CustomerName eq {Literal(customerName)}", "StartsOn desc", limit, cancellationToken);

    public Task<Rows<Ticket>> ListTicketsAsync(
        TicketStatus? status, string? customerName, int limit, CancellationToken cancellationToken)
    {
        var filters = new List<string>();
        if (status is { } value)
        {
            filters.Add($"Status eq {Literal(value.ToString())}");
        }

        if (customerName is not null)
        {
            filters.Add($"CustomerName eq {Literal(customerName)}");
        }

        return GetAsync<Ticket>(
            "Tickets", filters.Count == 0 ? null : string.Join(" and ", filters), "OpenedOn desc", limit, cancellationToken);
    }

    public async Task<IReadOnlyList<TicketCount>> CountTicketsAsync(CancellationToken cancellationToken) =>
        (await GetAsync<TicketCount>("TicketSummary", null, "Status", 10, cancellationToken)).Items;

    private async Task<Rows<T>> GetAsync<T>(
        string entity, string? filter, string orderBy, int limit, CancellationToken cancellationToken)
    {
        var query = new List<string> { $"$first={limit.ToString(CultureInfo.InvariantCulture)}", $"$orderby={Uri.EscapeDataString(orderBy)}" };
        if (filter is not null)
        {
            query.Add($"$filter={Uri.EscapeDataString(filter)}");
        }

        var page = await http.GetFromJsonAsync<Page<T>>($"api/{entity}?{string.Join('&', query)}", Json, cancellationToken)
            ?? throw new InvalidDataException($"Data API builder returned no {entity}.");
        return new Rows<T>(page.Value, page.NextLink is not null);
    }

    // An OData string literal. A quote inside it is written twice.
    private static string Literal(string value) => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    private sealed record Page<T>(IReadOnlyList<T> Value, string? NextLink);
}

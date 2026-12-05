using System.Text.RegularExpressions;

namespace AgenticAi.Application.BusinessData;

/// <summary>The data tools. Each one checks its input and returns a limited number of rows.</summary>
public sealed partial class BusinessDataUseCase(IBusinessData data)
{
    /// <summary>The most rows a tool returns, so that a result fits in the model's context.</summary>
    public const int MaxRows = 20;

    public async Task<ToolResult<Customer>> FindCustomerAsync(string name, CancellationToken cancellationToken) =>
        ToResult(await data.FindCustomersAsync(CheckName(name, nameof(name)), MaxRows, cancellationToken));

    public async Task<ToolResult<Order>> ListOrdersAsync(string customerName, CancellationToken cancellationToken) =>
        ToResult(await data.ListOrdersAsync(CheckName(customerName, "customer_name"), MaxRows, cancellationToken));

    public async Task<ToolResult<Ticket>> ListTicketsAsync(
        string? status, string? customerName, CancellationToken cancellationToken)
    {
        // Only the names: Enum.TryParse would also accept "1" and "open,closed".
        TicketStatus? parsed = string.IsNullOrWhiteSpace(status) ? null
            : Enum.GetValues<TicketStatus>().Cast<TicketStatus?>().FirstOrDefault(
                value => string.Equals(value.ToString(), status.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("status must be open, waiting or closed.", nameof(status));
        var name = string.IsNullOrWhiteSpace(customerName) ? null : CheckName(customerName, "customer_name");
        return ToResult(await data.ListTicketsAsync(parsed, name, MaxRows, cancellationToken));
    }

    public async Task<ToolResult<TicketCount>> CountTicketsAsync(CancellationToken cancellationToken)
    {
        var counts = await data.CountTicketsAsync(cancellationToken);
        return new ToolResult<TicketCount>(counts, counts.Count, HasMore: false);
    }

    private static ToolResult<T> ToResult<T>(Rows<T> rows) => new(rows.Items, rows.Items.Count, rows.HasMore);

    // A name, not a query: letters, spaces, hyphens, apostrophes and full stops.
    private static string CheckName(string? name, string parameter)
    {
        var trimmed = Spaces().Replace(name?.Trim() ?? "", " ");
        return Name().IsMatch(trimmed)
            ? trimmed
            : throw new ArgumentException($"{parameter} must be a name of 2 to 100 letters.", parameter);
    }

    [GeneratedRegex(@"\A[\p{L}][\p{L} '’.\-]{1,99}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

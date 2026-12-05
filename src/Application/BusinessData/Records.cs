namespace AgenticAi.Application.BusinessData;

/// <summary>A customer, without contact details.</summary>
public sealed record Customer(int CustomerId, string Name, string Town, DateOnly JoinedOn);

/// <summary>A bike hire.</summary>
public sealed record Order(
    int OrderId, string CustomerName, string Bike, string Station, DateOnly StartsOn, string Duration, decimal Price, string Status);

/// <summary>A support ticket. The subject is written by customers, so it is untrusted text.</summary>
public sealed record Ticket(
    int TicketId, string CustomerName, DateOnly OpenedOn, string Status, string Category, string Subject);

/// <summary>The number of tickets in one status.</summary>
public sealed record TicketCount(string Status, int Tickets);

public enum TicketStatus
{
    Open,
    Waiting,
    Closed,
}

/// <summary>Some of the rows that matched. HasMore is true if there were more than the limit.</summary>
public sealed record Rows<T>(IReadOnlyList<T> Items, bool HasMore);

/// <summary>What a tool returns: the rows, how many there are, and whether more matched than were returned.</summary>
public sealed record ToolResult<T>(IReadOnlyList<T> Rows, int RowCount, bool HasMore);

/// <summary>Reads the business data. Every method is read-only.</summary>
public interface IBusinessData
{
    Task<Rows<Customer>> FindCustomersAsync(string name, int limit, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<Rows<Order>> ListOrdersAsync(string customerName, int limit, CancellationToken cancellationToken);

    /// <summary>Newest first. A null filter matches everything.</summary>
    Task<Rows<Ticket>> ListTicketsAsync(
        TicketStatus? status, string? customerName, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<TicketCount>> CountTicketsAsync(CancellationToken cancellationToken);
}

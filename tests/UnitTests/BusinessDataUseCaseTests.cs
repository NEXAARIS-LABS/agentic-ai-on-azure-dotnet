using AgenticAi.Application.BusinessData;

namespace AgenticAi.UnitTests;

public class BusinessDataUseCaseTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Maya Patel", "Maya Patel")]
    [InlineData("  Owen   Hughes ", "Owen Hughes")]
    [InlineData("Maya\nPatel", "Maya Patel")] // Any run of white space becomes one space.
    [InlineData("Seán O'Brien-Lacey", "Seán O'Brien-Lacey")]
    [InlineData("St. John", "St. John")]
    public async Task Tidies_a_name_before_looking_it_up(string name, string expected)
    {
        var data = new FakeBusinessData();

        await new BusinessDataUseCase(data).FindCustomerAsync(name, Cancellation);

        Assert.Equal(expected, data.Name);
        Assert.Equal(BusinessDataUseCase.MaxRows, data.Limit);
    }

    [Theory]
    [InlineData("")]
    [InlineData("M")]
    [InlineData("' or 1 eq 1")]
    [InlineData("Maya Patel; DROP TABLE Customers")]
    [InlineData("12345")]
    public async Task Rejects_anything_that_is_not_a_name(string name)
    {
        var data = new FakeBusinessData();

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => new BusinessDataUseCase(data).ListOrdersAsync(name, Cancellation));

        Assert.Equal("customer_name", exception.ParamName);
        Assert.Null(data.Name);
    }

    [Fact]
    public async Task Rejects_a_name_longer_than_100_characters()
    {
        var useCase = new BusinessDataUseCase(new FakeBusinessData());

        await useCase.FindCustomerAsync(new string('a', 100), Cancellation);
        await Assert.ThrowsAsync<ArgumentException>(() => useCase.FindCustomerAsync(new string('a', 101), Cancellation));
    }

    [Theory]
    [InlineData("open", TicketStatus.Open)]
    [InlineData(" Waiting ", TicketStatus.Waiting)]
    [InlineData("CLOSED", TicketStatus.Closed)]
    [InlineData(null, null)]
    [InlineData("", null)]
    public async Task Reads_the_ticket_status_in_any_case(string? status, TicketStatus? expected)
    {
        var data = new FakeBusinessData();

        await new BusinessDataUseCase(data).ListTicketsAsync(status, null, Cancellation);

        Assert.Equal(expected, data.Status);
        Assert.Null(data.Name);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("1")] // Enum.TryParse accepts numbers.
    [InlineData("7")]
    [InlineData("open,closed")]
    public async Task Rejects_an_unknown_ticket_status(string status)
    {
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => new BusinessDataUseCase(new FakeBusinessData()).ListTicketsAsync(status, null, Cancellation));

        Assert.Equal("status", exception.ParamName);
    }

    [Fact]
    public async Task Says_when_more_rows_matched_than_were_returned()
    {
        var data = new FakeBusinessData { HasMore = true };

        var result = await new BusinessDataUseCase(data).ListTicketsAsync("open", "Anna Cole", Cancellation);

        Assert.True(result.HasMore);
        Assert.Equal(1, result.RowCount);
        Assert.Equal("Anna Cole", data.Name);
    }

    private sealed class FakeBusinessData : IBusinessData
    {
        public string? Name { get; private set; }

        public TicketStatus? Status { get; private set; }

        public int Limit { get; private set; }

        public bool HasMore { get; init; }

        public Task<Rows<Customer>> FindCustomersAsync(string name, int limit, CancellationToken cancellationToken)
        {
            (Name, Limit) = (name, limit);
            return Task.FromResult(new Rows<Customer>([], HasMore));
        }

        public Task<Rows<Order>> ListOrdersAsync(string customerName, int limit, CancellationToken cancellationToken)
        {
            (Name, Limit) = (customerName, limit);
            return Task.FromResult(new Rows<Order>([], HasMore));
        }

        public Task<Rows<Ticket>> ListTicketsAsync(
            TicketStatus? status, string? customerName, int limit, CancellationToken cancellationToken)
        {
            (Status, Name, Limit) = (status, customerName, limit);
            return Task.FromResult(new Rows<Ticket>(
                [new(501, "Anna Cole", new DateOnly(2026, 11, 15), "Open", "Billing", "Refund")], HasMore));
        }

        public Task<IReadOnlyList<TicketCount>> CountTicketsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TicketCount>>([]);
    }
}

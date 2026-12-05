using System.Net;
using System.Text;
using AgenticAi.Application.BusinessData;
using AgenticAi.Infrastructure.BusinessData;

namespace AgenticAi.UnitTests;

public class DataApiBuilderClientTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Looks_up_a_customer_by_full_or_family_name_with_quotes_written_twice()
    {
        var handler = new FakeHandler("""{"value":[{"customerId":9,"name":"Seán O'Brien","town":"Harwick","joinedOn":"2025-03-01"}]}""");

        var rows = await CreateClient(handler).FindCustomersAsync("O'Brien", 20, Cancellation);

        Assert.Equal("/api/Customers", handler.Request!.AbsolutePath);
        Assert.Equal("$first=20&$orderby=Name&$filter=Name eq 'O''Brien' or FamilyName eq 'O''Brien'", Query(handler));
        var customer = Assert.Single(rows.Items);
        Assert.Equal(new Customer(9, "Seán O'Brien", "Harwick", new DateOnly(2025, 3, 1)), customer);
        Assert.False(rows.HasMore);
    }

    [Fact]
    public async Task Filters_tickets_by_status_and_customer_newest_first()
    {
        var handler = new FakeHandler("""{"value":[],"nextLink":"http://dab/api/Tickets?$after=abc"}""");

        var rows = await CreateClient(handler).ListTicketsAsync(TicketStatus.Waiting, "Anna Cole", 5, Cancellation);

        Assert.Equal(
            "$first=5&$orderby=OpenedOn desc&$filter=Status eq 'Waiting' and CustomerName eq 'Anna Cole'", Query(handler));
        Assert.True(rows.HasMore);
    }

    [Fact]
    public async Task Lists_every_ticket_without_a_filter()
    {
        var handler = new FakeHandler("""{"value":[]}""");

        await CreateClient(handler).ListTicketsAsync(null, null, 20, Cancellation);

        Assert.Equal("$first=20&$orderby=OpenedOn desc", Query(handler));
    }

    [Fact]
    public async Task Fails_when_data_api_builder_fails()
    {
        var handler = new FakeHandler("""{"error":{"code":"DatabaseOperationFailed"}}""", HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<HttpRequestException>(() => CreateClient(handler).CountTicketsAsync(Cancellation));
    }

    private static DataApiBuilderClient CreateClient(FakeHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://dab/") });

    private static string Query(FakeHandler handler) => Uri.UnescapeDataString(handler.Request!.Query.TrimStart('?'));

    private sealed class FakeHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Request = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}

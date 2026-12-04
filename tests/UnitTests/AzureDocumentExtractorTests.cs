using System.Net;
using System.Text;
using AgenticAi.Application.Knowledge;
using AgenticAi.Infrastructure.Documents;
using Azure;
using Azure.AI.DocumentIntelligence;
using Azure.Core.Pipeline;

namespace AgenticAi.UnitTests;

/// <summary>
/// Uses a response written from Microsoft's documented format, not one recorded from the live service.
/// </summary>
public class AzureDocumentExtractorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_headings_text_and_tables_in_order_and_drops_page_furniture()
    {
        using var service = new FakeService(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "layout-response.json"), Cancellation));

        var blocks = await ExtractAsync(service, "guide.pdf", [1, 2, 3]);

        Assert.Equal(
            [
                new DocumentBlock(BlockKind.Heading, "Bike guide", 1, 1),
                new DocumentBlock(BlockKind.Text, "Choose a bike.", 1),
                new DocumentBlock(BlockKind.Heading, "Prices", 1, 2),
                new DocumentBlock(BlockKind.Table, "| Bike | Bike | Price |\n|---|---|---|\n| Heron | Heron | £18 |\n| All bikes | All bikes | £5 |", 1),
                new DocumentBlock(BlockKind.Text, "Prices include VAT.", 2),
            ],
            blocks);
    }

    [Fact]
    public async Task Reads_markdown_itself_because_the_service_cannot()
    {
        using var service = new FakeService("{}");

        var blocks = await ExtractAsync(service, "faq.md", Encoding.UTF8.GetBytes("# Title\n\nText"));

        Assert.Equal([BlockKind.Heading, BlockKind.Text], blocks.Select(block => block.Kind));
        Assert.Equal(0, service.Requests);
    }

    private static Task<IReadOnlyList<DocumentBlock>> ExtractAsync(FakeService service, string name, byte[] content)
    {
        var options = new DocumentIntelligenceClientOptions { Transport = new HttpClientTransport(service) };
        options.Retry.MaxRetries = 0;
        var client = new DocumentIntelligenceClient(new Uri("https://test.example"), new AzureKeyCredential("unused"), options);
        return new AzureDocumentExtractor(client).ExtractAsync(new SourceDocument(name, content), Cancellation);
    }

    /// <summary>Accepts the document, then answers with the result at the address it gave.</summary>
    private sealed class FakeService(string result) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (request.Method == HttpMethod.Get)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(result, Encoding.UTF8, "application/json"),
                });
            }

            var accepted = new HttpResponseMessage(HttpStatusCode.Accepted);
            accepted.Headers.Add(
                "Operation-Location",
                "https://test.example/documentintelligence/documentModels/prebuilt-layout/analyzeResults/1?api-version=2024-11-30");
            return Task.FromResult(accepted);
        }
    }
}

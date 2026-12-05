using System.Net;
using System.Text.Json.Nodes;
using AgenticAi.Infrastructure.Models;

namespace AgenticAi.UnitTests;

public sealed class OllamaToolNameHandlerTests
{
    [Fact]
    public async Task Names_each_tool_result_after_its_call_in_order()
    {
        var sent = await SendAsync("/api/chat", """
            {"model":"m","messages":[
              {"role":"system","content":"Rules"},
              {"role":"user","content":"Question"},
              {"role":"assistant","content":"","tool_calls":[{"function":{"name":"list_tickets","arguments":{}}},{"function":{"name":"search_documents","arguments":{}}}]},
              {"role":"tool","content":"{\"CallId\":\"a\",\"Result\":{}}"},
              {"role":"tool","content":"{\"CallId\":\"b\",\"Result\":{}}"},
              {"role":"assistant","content":"","tool_calls":[{"function":{"name":"find_customer","arguments":{}}}]},
              {"role":"tool","content":"{\"CallId\":\"c\",\"Result\":{}}"}]}
            """);

        var names = sent!["messages"]!.AsArray().Select(message => message?["tool_name"]?.GetValue<string>());
        Assert.Equal([null, null, null, "list_tickets", "search_documents", null, "find_customer"], names);
        Assert.Equal("{\"CallId\":\"a\",\"Result\":{}}", sent["messages"]![3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Leaves_other_requests_as_they_are()
    {
        const string Body = """{"model":"m","prompt":"Hello"}""";

        var sent = await SendAsync("/api/embed", Body);

        Assert.Equal(Body, sent!.ToJsonString());
    }

    private static async Task<JsonNode?> SendAsync(string path, string body)
    {
        var inner = new RecordingHandler();
        using var client = new HttpClient(new OllamaToolNameHandler { InnerHandler = inner }) { BaseAddress = new Uri("http://localhost:11434") };

        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal("application/json", inner.ContentType);
        return JsonNode.Parse(inner.Body!);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public string? ContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            ContentType = request.Content.Headers.ContentType?.MediaType;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}

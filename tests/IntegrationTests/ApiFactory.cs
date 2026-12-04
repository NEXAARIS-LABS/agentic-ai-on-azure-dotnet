using AgenticAi.Application.Knowledge;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticAi.IntegrationTests;

/// <summary>Runs the API with a fixed set of search results, so it needs no database.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.AddSingleton<IKnowledgeSearch>(new FixedSearch(
            "You get 25 days of annual leave a year, plus bank holidays.")));
}

/// <summary>Finds the same passages whatever the question.</summary>
internal sealed class FixedSearch(params string[] passages) : IKnowledgeSearch
{
    public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FoundChunk>>(
            [.. passages.Select((text, index) => new FoundChunk($"{index}", $"document-{index + 1}.md", "Handbook", null, text))]);
}

using System.Text.Json;
using AgenticAi.Application;
using AgenticAi.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticAi.IntegrationTests;

/// <summary>Checks the real prompts against a real model. Skipped when Ollama isn't available.</summary>
public class GoldenSetTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Dictionary<string, GoldenCase> Cases =
        JsonSerializer.Deserialize<GoldenCase[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden-set.json")), JsonSerializerOptions.Web)!
        .ToDictionary(item => item.Name);

    public static TheoryData<string> Names => new(Cases.Keys);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Chat_reply_has_the_expected_properties(string name)
    {
        await Ollama.SkipIfUnavailableAsync(factory.Services);
        var expected = Cases[name];
        using var configured = factory.WithWebHostBuilder(host => host.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new FixedTime())));
        var chat = configured.Services.GetRequiredService<ChatUseCase>();

        var pieces = await chat.StreamReplyAsync(Ask(expected.Question), Cancellation).ToListAsync(Cancellation);

        var reply = string.Concat(pieces).Replace('’', '\'');
        TestContext.Current.TestOutputHelper?.WriteLine(reply);
        Assert.True(
            expected.ContainsAny is null || expected.ContainsAny.Any(text => Contains(reply, text)),
            $"Expected one of [{string.Join(", ", expected.ContainsAny ?? [])}] in: {reply}");
        Assert.DoesNotContain(expected.Excludes ?? [], text => Contains(reply, text));
        Assert.InRange(reply.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length, 1, expected.MaximumWords ?? int.MaxValue);
    }

    [Fact]
    public async Task Summary_reports_a_question_without_answering_it()
    {
        await Ollama.SkipIfUnavailableAsync(factory.Services);
        Assert.True(Conversation.TryCreate(
            [
                new(Speaker.User, "What is the tallest mountain in Wales?"),
                new(Speaker.Assistant, "Snowdon, at 1,085 metres."),
                new(Speaker.User, "Thanks. How long does it take to climb?"),
            ],
            out var conversation,
            out _));

        var summary = await factory.Services.GetRequiredService<SummaryUseCase>()
            .SummariseAsync(conversation, Cancellation);

        var points = string.Join(' ', summary.KeyPoints);
        TestContext.Current.TestOutputHelper?.WriteLine(points);
        Assert.Contains("Snowdon", points, StringComparison.Ordinal);
        Assert.DoesNotContain("hours", points, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Contains(string reply, string text) => reply.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static Conversation Ask(string question)
    {
        Assert.True(Conversation.TryCreate([new Message(Speaker.User, question)], out var conversation, out _));
        return conversation;
    }

    private sealed record GoldenCase(
        string Name, string Question, string[]? ContainsAny, string[]? Excludes, int? MaximumWords);

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2031, 6, 15, 12, 0, 0, TimeSpan.Zero);
    }
}

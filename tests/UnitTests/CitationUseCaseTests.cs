using AgenticAi.Application;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Prompts;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

public class CitationUseCaseTests
{
    private static readonly ChatReply Reply = CreateReply(withSource: true);

    [Fact]
    public async Task Marks_each_statement_with_its_source_or_as_unsupported()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply(
            """{"quotes":["You get 25 days of leave a year.","You can carry 10 days over."]}"""));

        var statements = await CheckAsync(client, "You get 25 days. You can carry 10 over.");

        Assert.Equal(
            [
                new Statement("You get 25 days. ", Support.QuoteVerified, 1, "You get 25 days of leave a year"),
                new Statement("You can carry 10 over.", Support.Missing),
            ],
            statements);

        // Goes on with the same conversation, with the instructions in the last message.
        Assert.Equal(["Answer", "Question", "You get 25 days. You can carry 10 over."], client.Messages.SkipLast(1).Select(message => message.Text));
        Assert.Equal("quotes", client.Options?.AdditionalProperties?[Prompt.IdKey]);
    }

    [Fact]
    public async Task A_refusal_needs_no_source_and_no_second_call()
    {
        var client = new FakeChatClient();

        var statement = Assert.Single(await CheckAsync(client, "This was not found in the documents or the data."));

        Assert.Equal(Support.NotNeeded, statement.Support);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task A_fact_next_to_a_refusal_is_still_checked()
    {
        var client = new FakeChatClient(_ => FakeChatClient.Reply("""{"quotes":[""]}"""));

        var statement = Assert.Single(
            await CheckAsync(client, "You get 30 days, but carrying them over was not found in the documents."));

        Assert.Equal(Support.Missing, statement.Support);
    }

    [Fact]
    public async Task Without_any_source_every_claim_is_unsupported_and_there_is_no_second_call()
    {
        var client = new FakeChatClient();

        var statement = Assert.Single(await CheckAsync(client, "You get 25 days.", CreateReply(withSource: false)));

        Assert.Equal(Support.Missing, statement.Support);
        Assert.Equal(0, client.Calls);
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("""{"quotes":[]}""")]
    [InlineData("{}")]
    public async Task An_invalid_second_reply_keeps_the_answer(string output)
    {
        var statements = await CheckAsync(new FakeChatClient(_ => FakeChatClient.Reply(output)), "You get 25 days.");

        Assert.Equal([new Statement("You get 25 days.", Support.NotChecked)], statements);
    }

    [Fact]
    public async Task A_failed_second_call_keeps_the_answer()
    {
        var statements = await CheckAsync(new FakeChatClient(_ => throw new HttpRequestException()), "You get 25 days.");

        Assert.Equal(Support.NotChecked, Assert.Single(statements).Support);
    }

    private static Task<IReadOnlyList<Statement>> CheckAsync(FakeChatClient client, string text, ChatReply? reply = null) =>
        new CitationUseCase(
            client, PromptProvider.Load(), Options.Create(new ModelOptions { Name = "test" }), NullLogger<CitationUseCase>.Instance)
            .CheckAsync(reply ?? Reply, text, TestContext.Current.CancellationToken);

    private static ChatReply CreateReply(bool withSource)
    {
        var reply = new ChatReply(isDataAvailable: true)
        {
            Messages = [new(ChatRole.System, "Answer"), new(ChatRole.User, "Question")],
        };
        if (withSource)
        {
            reply.AddSource("leave.docx", null, null, "You get 25 days of leave a year.");
        }

        return reply;
    }
}

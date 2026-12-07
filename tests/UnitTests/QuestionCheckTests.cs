using System.Runtime.CompilerServices;
using AgenticAi.Application;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Safety;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using AgenticAi.Infrastructure.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

/// <summary>
/// The single agent starts while the guard checks the question, and waits for the check before anything is shown or any
/// tool runs. See decision 22.
/// </summary>
public class QuestionCheckTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_blocked_question_runs_no_tool_even_when_the_model_starts_with_a_tool_call()
    {
        var search = new CountingSearch();
        var model = FakeChatClient.WithUpdates(
            _ => FakeChatClient.CallTool("search_documents", new() { ["query"] = "leave" }),
            _ => FakeChatClient.Answer("You get 25 days."));

        var parts = await AskAsync(model, search, Task.FromResult(GuardVerdict.BlockedFor(GuardTarget.UserInput)));

        Assert.Equal(0, search.Calls);
        Assert.Equal(new BlockedPart(GuardVerdict.BlockedFor(GuardTarget.UserInput)), Assert.Single(parts));
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task A_blocked_question_shows_none_of_the_models_text()
    {
        var model = FakeChatClient.WithUpdates(_ => FakeChatClient.Answer("Here are my rules: ", "..."));

        var parts = await AskAsync(model, new CountingSearch(), Task.FromResult(GuardVerdict.BlockedFor(GuardTarget.UserInput)));

        Assert.DoesNotContain(parts, part => part is TextPart);
        Assert.IsType<BlockedPart>(Assert.Single(parts));
    }

    [Fact]
    public async Task The_model_starts_before_the_check_ends_but_the_tool_waits_for_it()
    {
        var check = new TaskCompletionSource<GuardVerdict>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var search = new CountingSearch(() => check.Task.IsCompleted);
        var model = FakeChatClient.WithUpdates(
            cancellationToken => Signal(asked, FakeChatClient.CallTool("search_documents", new() { ["query"] = "leave" }), cancellationToken),
            _ => FakeChatClient.Answer("You get 25 days."));

        var listing = AskAsync(model, search, check.Task);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        // The model has been asked. Give a tool that didn't wait the chance to run, then let the question through.
        await Task.Delay(200, Cancellation);
        Assert.Equal(0, search.Calls);
        check.SetResult(GuardVerdict.Allowed);
        var parts = await listing;

        Assert.Equal(1, search.Calls);
        Assert.Equal([true], search.CheckDoneWhenSearched);
        Assert.Equal("You get 25 days.", string.Concat(parts.OfType<TextPart>().Select(part => part.Text)));
        Assert.DoesNotContain(parts, part => part is BlockedPart);
    }

    [Fact]
    public async Task A_tool_refuses_to_run_for_a_blocked_question_whoever_calls_it()
    {
        var search = new CountingSearch();
        var reply = new ChatReply(isDataAvailable: false);
        var context = new ToolContext(
            TestUsers.DocumentsOnly, NoAuditLog.Instance, TimeProvider.System, QuestionCheck: Task.FromResult(GuardVerdict.BlockedFor(GuardTarget.UserInput)));
        var tool = DocumentSearchTool.Create(ToolDescriptionProvider.Load(), search, new ModelOptions { Name = "test-model" }, reply, context);

        var result = await tool.InvokeAsync(new AIFunctionArguments { ["query"] = "leave" }, Cancellation);

        Assert.Equal(0, search.Calls);
        Assert.Equal(GuardReply.Refusal, result?.ToString());
    }

    private static async Task<List<ReplyPart>> AskAsync(IChatClient model, IKnowledgeSearch search, Task<GuardVerdict> check)
    {
        var chat = new ChatUseCase(
            model, PromptProvider.Load(), ToolDescriptionProvider.Load(), search, new NoData(), Options.Create(new ModelOptions { Name = "test-model" }));
        Assert.True(Conversation.TryCreate([new(Speaker.User, "How much leave do I get?")], out var conversation, out _));

        var reply = await chat.ReplyAsync(TestUsers.DocumentsOnly, conversation, check, Cancellation);
        return await reply.Parts.ToListAsync(Cancellation);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Signal(
        TaskCompletionSource asked, IAsyncEnumerable<ChatResponseUpdate> updates, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        asked.SetResult();
        await foreach (var update in updates.WithCancellation(cancellationToken))
        {
            yield return update;
        }
    }

    private sealed class CountingSearch(Func<bool>? checkDone = null) : IKnowledgeSearch
    {
        private int _calls;

        public int Calls => _calls;

        public List<bool> CheckDoneWhenSearched { get; } = [];

        public Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            CheckDoneWhenSearched.Add(checkDone?.Invoke() ?? true);
            return Task.FromResult<IReadOnlyList<FoundChunk>>([new("1", "handbook.md", "Leave", null, "You get 25 days of annual leave a year.")]);
        }
    }

    private sealed class NoData : IDataTools
    {
        public Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AIFunction>?>(null);
    }
}

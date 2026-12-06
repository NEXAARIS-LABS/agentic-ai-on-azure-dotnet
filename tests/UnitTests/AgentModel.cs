using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;

namespace AgenticAi.UnitTests;

/// <summary>
/// Stands in for the model on the multi-agent path. It replies by prompt id: the orchestrator plans, the retriever and
/// the data agent call their tool once and then say "done", the answer prompt answers, and the verifier gives verdicts.
/// The single agent's chat prompt searches once, then answers, with or without the lookup rule. The rewrite prompt returns
/// <see cref="Rewritten"/>.
/// </summary>
internal sealed class AgentModel : IChatClient
{
    private readonly ConcurrentQueue<string> _answers = new();
    private readonly ConcurrentQueue<string[]> _verdicts = new();
    private string _lastAnswer = "Anna Cole has 2 tickets.";

    public string Plan { get; set; } =
        """{"steps":[{"specialist":"data","task":"List the support tickets of Anna Cole."},{"specialist":"documents","task":"Find how long a refund takes."}]}""";

    /// <summary>Runs before each call, with the prompt id. A test can delay, fail or cancel there.</summary>
    public Func<string, CancellationToken, Task>? BeforeCall { get; set; }

    /// <summary>
    /// As if the API stopped during this call: cancels the question, then holds the call until the run cancels it, so
    /// the call never finishes. The workflow's run loop has its own token, which is cancelled only when the stopped
    /// reply is disposed, so the call has to wait for that rather than check its token at once. The question is
    /// cancelled on another thread, so that the run isn't disposed from inside its own call.
    /// </summary>
    public static async Task StopDuringCallAsync(CancellationTokenSource question, CancellationToken call)
    {
        _ = Task.Run(() => question.Cancel(), CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(30), call);
        throw new TimeoutException("The run didn't cancel the call after the question was cancelled.");
    }

    public UsageDetails Usage { get; set; } = new() { InputTokenCount = 100, OutputTokenCount = 20 };

    /// <summary>
    /// The single agent asks for another search every time, even when the tools have been taken away, as the local model
    /// did at the tool-round limit. Its reply then has no text.
    /// </summary>
    public bool KeepsSearching { get; set; }

    /// <summary>What the rewrite prompt returns for a follow-up question.</summary>
    public string Rewritten { get; set; } = "How long does a Kestrel battery take to charge?";

    /// <summary>Why the rewrite stopped, as the provider reports it.</summary>
    public ChatFinishReason? RewriteFinish { get; set; }

    /// <summary>Every request, with the prompt id that made it.</summary>
    public ConcurrentQueue<(string Prompt, IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Requests { get; } = new();

    public IEnumerable<(string Prompt, IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> RequestsFor(string prompt) =>
        Requests.Where(request => request.Prompt == prompt);

    /// <summary>The answers to give, in order. The last one is repeated.</summary>
    public AgentModel Answers(params string[] answers)
    {
        foreach (var answer in answers)
        {
            _answers.Enqueue(answer);
        }

        return this;
    }

    /// <summary>The verdicts to give, one list for each check. Without any, every statement is supported.</summary>
    public AgentModel Verdicts(params string[][] checks)
    {
        foreach (var check in checks)
        {
            _verdicts.Enqueue(check);
        }

        return this;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sent = messages.ToList();
        var prompt = options?.AdditionalProperties?.GetValueOrDefault(Prompt.IdKey) as string ?? "";
        Requests.Enqueue((prompt, sent, options?.Clone()));
        if (BeforeCall is { } before)
        {
            await before(prompt, cancellationToken);
        }

        var hasToolResult = sent[^1].Contents.OfType<FunctionResultContent>().Any();
        yield return prompt switch
        {
            "orchestrator" => Text(Plan),
            "chat" or "chat-lookup" when KeepsSearching => Call("search_documents", new() { ["query"] = "refund" }),
            "retriever" or "chat" or "chat-lookup" when !hasToolResult => Call("search_documents", new() { ["query"] = "refund" }),
            "chat" or "chat-lookup" => Text(NextAnswer()),
            "rewrite" => new ChatResponseUpdate(ChatRole.Assistant, Rewritten) { FinishReason = RewriteFinish },
            "data" when !hasToolResult => Call("list_tickets", []),
            "retriever" or "data" => Text("done"),
            "answer" => Text(NextAnswer()),
            "verifier" => Text(NextVerdicts(sent[^1].Text)),
            _ => Text("Hello."),
        };
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(Usage)]);
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private string NextAnswer()
    {
        if (_answers.TryDequeue(out var answer))
        {
            _lastAnswer = answer;
        }

        return _lastAnswer;
    }

    private string NextVerdicts(string request)
    {
        using var input = JsonDocument.Parse(request);
        var count = input.RootElement.GetProperty("statements").GetArrayLength();
        var verdicts = _verdicts.TryDequeue(out var given) ? given : [.. Enumerable.Repeat("supported", count)];
        return JsonSerializer.Serialize(new { verdicts = verdicts.Select((verdict, index) => new { statement = index + 1, verdict }) });
    }

    private static ChatResponseUpdate Text(string text) => new(ChatRole.Assistant, text);

    private static ChatResponseUpdate Call(string name, Dictionary<string, object?> arguments) =>
        new(ChatRole.Assistant, [new FunctionCallContent($"call-{name}-{Guid.NewGuid():N}", name, arguments)]);
}

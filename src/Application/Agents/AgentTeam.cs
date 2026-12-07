using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgenticAi.Application.Knowledge;
using AgenticAi.Application.Prompts;
using AgenticAi.Application.Tools;
using AgenticAi.Domain;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Agents;

/// <summary>
/// The four agents of a run. Each one is an Agent Framework agent with its own prompt. The retriever can only search the
/// documents and the data agent can only call the data tools. The orchestrator and the verifier have no tools.
/// </summary>
/// <remarks>
/// Evidence always travels as JSON in a message of its own, so text from a document or a row stays data at every
/// handoff. A specialist's own words are never passed on: only the results of the tools it called.
/// </remarks>
internal sealed class AgentTeam
{
    public const string Orchestrator = "orchestrator";
    public const string Retriever = "retriever";
    public const string Data = "data";
    public const string Verifier = "verifier";

    /// <summary>The activity source for agent and workflow spans. They never hold questions, answers or tool results.</summary>
    public const string TelemetrySource = "AgenticAi.Agents";

    private static readonly string[] Specialists = ["documents", "data"];
    private static readonly string[] PlanStepFields = ["specialist", "task"];
    private static readonly string[] PlanFields = ["steps"];
    private static readonly string[] VerdictNames = ["supported", "wrong_figure", "not_in_sources", "wrong_source"];
    private static readonly string[] VerdictFields = ["statement", "verdict"];
    private static readonly string[] VerdictsFields = ["verdicts"];

    private readonly IChatClient _client;
    private readonly IPromptProvider _prompts;
    private readonly ModelOptions _model;
    private readonly AgentOptions _limits;
    private readonly RunUsage _usage;
    private readonly ChatReply _reply;
    private readonly AIFunction _search;
    private readonly IReadOnlyList<AIFunction>? _dataTools;
    private readonly ToolContext _context;

    /// <param name="client">The model, without function calling. Each agent with tools adds its own, with its own limit.</param>
    /// <param name="dataTools">Null if the data tools are unavailable, or the user may not use them.</param>
    /// <param name="context">Who is asking, for the tools' checks and the audit trail.</param>
    public AgentTeam(
        IChatClient client,
        IPromptProvider prompts,
        IToolDescriptions descriptions,
        IKnowledgeSearch search,
        IReadOnlyList<AIFunction>? dataTools,
        ModelOptions model,
        AgentOptions limits,
        RunUsage usage,
        ChatReply reply,
        ToolContext context)
    {
        _client = client;
        _prompts = prompts;
        _model = model;
        _limits = limits;
        _usage = usage;
        _reply = reply;
        _context = context;
        _search = DocumentSearchTool.Create(descriptions, search, model, reply, context, Retriever);
        _dataTools = dataTools;
    }

    public RunUsage Usage => _usage;

    public ChatReply Reply => _reply;

    public AgentOptions Limits => _limits;

    /// <summary>Brings the reply's sources and the usage up to date with a state from a checkpoint.</summary>
    public void Restore(RunState state)
    {
        _reply.RestoreFrom(state);
        _usage.Restore(state.Usage);
    }

    /// <summary>Plans from the question and the earlier turns only, before any document or row has been read.</summary>
    public async Task<IReadOnlyList<PlanStep>> PlanAsync(RunState state, CancellationToken cancellationToken)
    {
        var prompt = _prompts.Render(
            PromptDefinition.Orchestrator,
            new Dictionary<string, string> { ["max_steps"] = _limits.MaxSteps.ToString(CultureInfo.InvariantCulture) });
        var options = prompt.CreateOptions(_model);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(PlanSchema(_limits.MaxSteps), "plan");

        var response = await CreateAgent(Orchestrator, options, withTools: false).RunAsync(
            [new(ChatRole.System, prompt.Text), .. History(state), new(ChatRole.User, state.Question)],
            cancellationToken: cancellationToken);
        return ParsePlan(response.Text, _limits.MaxSteps);
    }

    /// <summary>Runs one step of the plan. Its tool calls are recorded on the reply. What the specialist writes is dropped.</summary>
    public async Task RunSpecialistAsync(PlanStep step, RunState state, CancellationToken cancellationToken)
    {
        var (name, definition, tools) = step.Specialist switch
        {
            Specialist.Documents => (Retriever, PromptDefinition.Retriever, (IReadOnlyList<AITool>)[_search]),
            _ => (Data, PromptDefinition.DataAgent, [.. (_dataTools ?? []).Select(tool => new RecordedTool(tool, _reply, _context, Data))]),
        };

        var prompt = _prompts.Render(definition, new Dictionary<string, string>());
        var options = prompt.CreateOptions(_model);
        options.Tools = [.. tools];

        List<ChatMessage> messages = [new(ChatRole.System, prompt.Text), new(ChatRole.User, step.Task)];
        if (state.Sources.Count > 0)
        {
            // An earlier step's results, such as the station from a customer's latest hire. Still data.
            messages.Add(new(ChatRole.User, Evidence.Write(state.Sources, "earlier_evidence")));
        }

        await CreateAgent(name, options, withTools: true).RunAsync(messages, cancellationToken: cancellationToken);
    }

    /// <summary>Writes the answer from the evidence, streaming it. On a retry, the rejected statements come with it.</summary>
    public IAsyncEnumerable<string> AnswerAsync(RunState state, CancellationToken cancellationToken) =>
        AnswerFromEvidenceAsync(new UsageMeterChatClient(_client, Orchestrator, _usage), Orchestrator, _prompts, _model, state, cancellationToken);

    /// <summary>
    /// Writes the answer with the answer prompt and no tools, from the evidence sent as data. The answer step uses it, and
    /// so does the single agent when its reply has no text.
    /// </summary>
    /// <param name="client">The model, without function calling, counted under <paramref name="name"/>.</param>
    internal static async IAsyncEnumerable<string> AnswerFromEvidenceAsync(
        IChatClient client, string name, IPromptProvider prompts, ModelOptions model, RunState state, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var prompt = prompts.Render(PromptDefinition.Answer, new Dictionary<string, string>());
        var options = prompt.CreateOptions(model);
        List<ChatMessage> messages = [new(ChatRole.System, prompt.Text), .. History(state), .. EvidenceMessages(state)];

        await foreach (var update in CreateAgent(client, name, options, toolRounds: null)
            .RunStreamingAsync(messages, cancellationToken: cancellationToken))
        {
            if (update.Text.Length > 0)
            {
                yield return update.Text;
            }
        }
    }

    /// <summary>Checks each statement against the passages and rows, including every figure.</summary>
    public Task<IReadOnlyList<Verdict>> VerifyAsync(
        RunState state, IReadOnlyList<string> statements, CancellationToken cancellationToken) =>
        new AnswerVerifier(new UsageMeterChatClient(_client, Verifier, _usage), _prompts, _model)
            .VerifyAsync(state.Question, statements, state.Sources, cancellationToken);

    /// <summary>The evidence and the question, as the answer was written from them. The quote check goes on from these.</summary>
    public static IReadOnlyList<ChatMessage> EvidenceMessages(RunState state)
    {
        var evidence = Evidence.ToJson(state.Sources);
        var data = new JsonObject { ["evidence"] = evidence };
        var unfinished = state.Steps.Where(step => step.Outcome is not StepOutcome.Done).ToList();
        if (unfinished.Count > 0)
        {
            data["unfinished_steps"] = new JsonArray([.. unfinished.Select(step => new JsonObject
            {
                ["specialist"] = step.Specialist.ToString().ToLowerInvariant(),
                ["outcome"] = step.Outcome.ToString().ToLowerInvariant(),
            })]);
        }

        if (state.Rejected is { Count: > 0 } rejected)
        {
            // Statements the verifier rejected last time. They are model output, so they stay data too.
            data["rejected_statements"] = new JsonArray([.. rejected.Select(verdict => new JsonObject
            {
                ["text"] = verdict.Text,
                ["reason"] = Reason(verdict.Kind),
            })]);
        }

        return [new(ChatRole.User, data.ToJsonString(ChatUseCase.Json)), new(ChatRole.User, state.Question)];
    }

    internal static IReadOnlyList<PlanStep> ParsePlan(string json, int maximumSteps)
    {
        using var document = JsonDocument.Parse(json);
        return
        [
            .. document.RootElement.GetProperty("steps").EnumerateArray()
                .Select(step => (
                    Specialist: step.TryGetProperty("specialist", out var specialist) ? specialist.GetString() : null,
                    Task: step.TryGetProperty("task", out var task) ? task.GetString()?.Trim() : null))
                .Where(step => step.Task is { Length: > 0 })
                .Select(step => step.Specialist switch
                {
                    "documents" => new PlanStep(Specialist.Documents, Shorten(step.Task!)),
                    "data" => new PlanStep(Specialist.Data, Shorten(step.Task!)),
                    _ => null,
                })
                .OfType<PlanStep>()
                .Take(maximumSteps),
        ];
    }

    // Every statement needs exactly one verdict the app knows. Anything else is an invalid response, which the callers
    // show as not checked, so a statement can't pass by being left out or judged twice.
    internal static IReadOnlyList<Verdict> ParseVerdicts(string json, IReadOnlyList<string> statements)
    {
        using var document = JsonDocument.Parse(json);
        var given = new Dictionary<int, VerdictKind>();
        foreach (var item in document.RootElement.GetProperty("verdicts").EnumerateArray())
        {
            var valid = item.TryGetProperty("statement", out var number) && number.TryGetInt32(out var index)
                && index >= 1 && index <= statements.Count
                && item.TryGetProperty("verdict", out var verdict) && Kind(verdict.GetString()) is not null
                && given.TryAdd(index, Kind(verdict.GetString())!.Value);
            if (!valid)
            {
                throw new InvalidDataException("The verifier gave a verdict that isn't one per statement.");
            }
        }

        return given.Count == statements.Count
            ? [.. statements.Select((text, index) => new Verdict(index + 1, text, given[index + 1]))]
            : throw new InvalidDataException("The verifier left a statement without a verdict.");
    }

    private OpenTelemetryAgent CreateAgent(string name, ChatOptions options, bool withTools) =>
        CreateAgent(new UsageMeterChatClient(_client, name, _usage), name, options, withTools ? _limits.MaxToolRounds : null);

    /// <param name="toolRounds">The most rounds of tool calls, for an agent with tools. Null for one without.</param>
    internal static OpenTelemetryAgent CreateAgent(IChatClient client, string name, ChatOptions options, int? toolRounds)
    {
        if (toolRounds is { } rounds)
        {
            // After the last round the tools are removed, so the specialist has to stop.
            client = new FunctionInvokingChatClient(client) { MaximumIterationsPerRequest = rounds };
        }

        var agent = new ChatClientAgent(client, new ChatClientAgentOptions
        {
            Name = name,
            ChatOptions = options,
            UseProvidedChatClientAsIs = true,
        });

        // Set explicitly, because an environment variable can otherwise add message content to the trace.
        return new OpenTelemetryAgent(agent, TelemetrySource) { EnableSensitiveData = false };
    }

    private static IEnumerable<ChatMessage> History(RunState state) =>
        state.History.Select(message => new ChatMessage(message.Speaker is Speaker.User ? ChatRole.User : ChatRole.Assistant, message.Text));

    private static string Shorten(string task) => task.Length <= 300 ? task : task[..300];

    private static VerdictKind? Kind(string? verdict) => verdict switch
    {
        "supported" => VerdictKind.Supported,
        "wrong_figure" => VerdictKind.WrongFigure,
        "not_in_sources" => VerdictKind.NotInSources,
        "wrong_source" => VerdictKind.WrongSource,
        _ => null,
    };

    private static string Reason(VerdictKind kind) => kind switch
    {
        VerdictKind.WrongFigure => "wrong_figure",
        VerdictKind.NotInSources => "not_in_sources",
        VerdictKind.WrongSource => "wrong_source",
        _ => "supported",
    };

    private static JsonElement PlanSchema(int maximumSteps) => JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = new Dictionary<string, object>
        {
            ["steps"] = new Dictionary<string, object>
            {
                ["type"] = "array",
                ["maxItems"] = maximumSteps,
                ["items"] = new Dictionary<string, object>
                {
                    ["type"] = "object",
                    ["properties"] = new Dictionary<string, object>
                    {
                        ["specialist"] = new Dictionary<string, object> { ["type"] = "string", ["enum"] = Specialists },
                        ["task"] = new Dictionary<string, object> { ["type"] = "string" },
                    },
                    ["required"] = PlanStepFields,
                },
            },
        },
        ["required"] = PlanFields,
    });

    internal static JsonElement VerdictSchema(int statements) => JsonSerializer.SerializeToElement(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = new Dictionary<string, object>
        {
            ["verdicts"] = new Dictionary<string, object>
            {
                ["type"] = "array",
                ["minItems"] = statements,
                ["maxItems"] = statements,
                ["items"] = new Dictionary<string, object>
                {
                    ["type"] = "object",
                    ["properties"] = new Dictionary<string, object>
                    {
                        ["statement"] = new Dictionary<string, object> { ["type"] = "integer" },
                        ["verdict"] = new Dictionary<string, object>
                        {
                            ["type"] = "string",
                            ["enum"] = VerdictNames,
                        },
                    },
                    ["required"] = VerdictFields,
                },
            },
        },
        ["required"] = VerdictsFields,
    });
}

/// <summary>Writes numbered sources as JSON, the only form in which evidence passes between agents.</summary>
internal static class Evidence
{
    public static JsonArray ToJson(IEnumerable<Citation> sources) =>
        new([.. sources.Select(source => new JsonObject
        {
            ["number"] = source.Number,
            ["source"] = source.Source,
            ["section"] = source.Section,
            ["text"] = source.Text,
        })]);

    public static string Write(IEnumerable<Citation> sources, string name) =>
        new JsonObject { [name] = ToJson(sources) }.ToJsonString(ChatUseCase.Json);
}

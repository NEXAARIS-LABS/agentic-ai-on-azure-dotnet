using System.Collections.Concurrent;
using AgenticAi.Application.Tools;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application;

/// <summary>A reply as it streams. Its sources grow as the model calls tools.</summary>
public sealed class ChatReply
{
    private readonly Lock _lock = new();
    private readonly List<Citation> _sources = [];
    private readonly ConcurrentQueue<ReplyPart> _pending = new();
    private bool _isDataAvailable;
    private long _tokensUsed;

    /// <param name="isDataPermitted">False if the user's role allows document search only.</param>
    internal ChatReply(bool isDataAvailable, bool isDataPermitted = true)
    {
        _isDataAvailable = isDataAvailable && isDataPermitted;
        if (!isDataPermitted)
        {
            _pending.Enqueue(new NoticePart(NoticePart.DataNotPermitted));
        }
        else if (!isDataAvailable)
        {
            _pending.Enqueue(new NoticePart(NoticePart.DataUnavailable));
        }
    }

    /// <summary>The tool calls, the answer and any notices, in the order they happen.</summary>
    public IAsyncEnumerable<ReplyPart> Parts { get; internal set; } = AsyncEnumerable.Empty<ReplyPart>();

    /// <summary>False if the data tools couldn't be reached, one of them failed, or the user may not use them.</summary>
    public bool IsDataAvailable
    {
        get
        {
            lock (_lock)
            {
                return _isDataAvailable;
            }
        }
    }

    /// <summary>
    /// The tokens the model used for this reply so far, for the daily budget. A resumed run counts only what it used
    /// after resuming. The quote check isn't counted.
    /// </summary>
    public long TokensUsed => Interlocked.Read(ref _tokensUsed);

    public IReadOnlyList<Citation> Sources
    {
        get
        {
            lock (_lock)
            {
                return [.. _sources];
            }
        }
    }

    /// <summary>What was sent to the model and what it called, so that the conversation can go on. Set when the reply ends.</summary>
    internal IReadOnlyList<ChatMessage> Messages { get; set; } = [];

    /// <summary>The agent run behind the reply, which can be resumed if it stops. Null on the single-agent path.</summary>
    public string? RunId { get; internal set; }

    /// <summary>True once the agents have finished, so the run's checkpoints can be deleted.</summary>
    public bool IsComplete { get; internal set; }

    /// <summary>The question being answered. A resumed run has it from its checkpoint.</summary>
    public string? Question { get; internal set; }

    /// <summary>True once this reply has streamed an answer. A run resumed straight into the check hasn't.</summary>
    internal bool AnswerShown { get; set; }

    /// <summary>The conversation the reply belongs to.</summary>
    public string? SessionId { get; internal set; }

    /// <summary>The guard's checks of the passages and rows the tools returned, with their timings and reasons.</summary>
    public Safety.GuardLog GuardLog { get; } = new();

    internal Citation AddSource(string source, string? section, int? page, string text)
    {
        lock (_lock)
        {
            var citation = new Citation(_sources.Count + 1, source, section, page, text);
            _sources.Add(citation);
            return citation;
        }
    }

    internal void Record(ToolCall call) => _pending.Enqueue(new ToolPart(call));

    internal void AddTokens(long tokens) => Interlocked.Add(ref _tokensUsed, tokens);

    internal void Add(ReplyPart part) => _pending.Enqueue(part);

    /// <summary>Puts back the sources of a run that resumed from a checkpoint, with their numbers.</summary>
    internal void RestoreFrom(Agents.RunState state)
    {
        lock (_lock)
        {
            _sources.AddRange(state.Sources.Skip(_sources.Count));
        }
    }

    internal void MarkDataUnavailable()
    {
        lock (_lock)
        {
            if (!_isDataAvailable)
            {
                return;
            }

            _isDataAvailable = false;
        }

        _pending.Enqueue(new NoticePart(NoticePart.DataUnavailable));
    }

    internal IEnumerable<ReplyPart> TakeParts()
    {
        while (_pending.TryDequeue(out var part))
        {
            yield return part;
        }
    }
}

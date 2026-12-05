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

    internal ChatReply(bool isDataAvailable)
    {
        _isDataAvailable = isDataAvailable;
        if (!isDataAvailable)
        {
            _pending.Enqueue(new NoticePart(NoticePart.DataUnavailable));
        }
    }

    /// <summary>The tool calls, the answer and any notices, in the order they happen.</summary>
    public IAsyncEnumerable<ReplyPart> Parts { get; internal set; } = AsyncEnumerable.Empty<ReplyPart>();

    /// <summary>False if the data tools couldn't be reached, or one of them failed.</summary>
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

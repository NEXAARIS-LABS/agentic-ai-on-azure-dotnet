using System.Text.Json;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Tools;

/// <summary>What a data tool returns: the rows, how many there are, and whether more matched than were returned.</summary>
public sealed record DataToolResult(IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> Rows, int RowCount, bool HasMore);

/// <summary>The data tools, wherever they run. Each one returns a <see cref="DataToolResult"/>.</summary>
public interface IDataTools
{
    /// <summary>The tools, or null if they can't be reached right now.</summary>
    Task<IReadOnlyList<AIFunction>?> GetToolsAsync(CancellationToken cancellationToken);
}

/// <summary>A data tool rejected its arguments. The message tells the model what to change.</summary>
public sealed class DataToolException : Exception
{
    public DataToolException()
    {
    }

    public DataToolException(string message)
        : base(message)
    {
    }

    public DataToolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

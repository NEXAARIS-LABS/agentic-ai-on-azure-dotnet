using System.Diagnostics;

namespace AgenticAi.Application.Knowledge;

/// <summary>Traces of indexing and search. They hold counts and file names, never text or questions.</summary>
internal static class KnowledgeTelemetry
{
    public const string ChunkCount = "chunk.count";
    public const string DocumentName = "document.name";
    public const string StatementCount = "statement.count";
    public const string VerifiedCount = "statement.verified_count";

    private static readonly ActivitySource Source = new("AgenticAi.Knowledge");

    public static Activity? Start(string step) => Source.StartActivity(step);
}

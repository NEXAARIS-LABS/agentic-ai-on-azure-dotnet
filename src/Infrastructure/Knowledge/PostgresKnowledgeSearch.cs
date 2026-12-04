using AgenticAi.Application.Knowledge;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using Npgsql;

namespace AgenticAi.Infrastructure.Knowledge;

/// <summary>Searches by meaning and by keyword, then merges the two lists.</summary>
/// <remarks>The connector's own hybrid search needs every word of a question to match, so it isn't used.</remarks>
internal sealed class PostgresKnowledgeSearch(
    VectorStoreCollection<Guid, ChunkRecord> collection,
    Embedder embedder,
    IOptions<KnowledgeStoreOptions> options) : IKnowledgeSearch
{
    private const int MinimumCandidates = 20;

    // Matches any word of the question. Headings count for more than text. The index comes from ChunkRecord.
    private const string KeywordSearch = """
        WITH question AS (SELECT replace(plainto_tsquery('english', $1)::text, '&', '|')::tsquery AS query)
        SELECT "Id"
        FROM "{0}", question
        WHERE to_tsvector('english', "Text") @@ query OR to_tsvector('english', "Section") @@ query
        ORDER BY ts_rank_cd(
            setweight(to_tsvector('english', coalesce("Section", '')), 'A') || to_tsvector('english', "Text"), query) DESC
        LIMIT $2
        """;

    private readonly NpgsqlDataSource _database = (NpgsqlDataSource)collection.GetService(typeof(NpgsqlDataSource))!;

    private readonly int _candidates = Math.Max(MinimumCandidates, options.Value.Top);

    private readonly string _keywordSearch =
        KeywordSearch.Replace("{0}", options.Value.Index.Replace("\"", "\"\"", StringComparison.Ordinal), StringComparison.Ordinal);

    public async Task<IReadOnlyList<FoundChunk>> SearchAsync(string question, CancellationToken cancellationToken)
    {
        var embedding = await embedder.EmbedQuestionAsync(question, cancellationToken);
        var byMeaning = await collection.SearchAsync(embedding, _candidates, cancellationToken: cancellationToken)
            .Select(result => result.Record.Id)
            .ToListAsync(cancellationToken);
        var byKeyword = await SearchKeywordsAsync(question, cancellationToken);

        var best = ReciprocalRankFusion.Fuse(options.Value.Top, byMeaning, byKeyword);
        var records = await collection.GetAsync(best, cancellationToken: cancellationToken)
            .ToDictionaryAsync(record => record.Id, cancellationToken: cancellationToken);
        return [.. best.Where(records.ContainsKey).Select(id => records[id].ToFoundChunk())];
    }

    private async Task<List<Guid>> SearchKeywordsAsync(string question, CancellationToken cancellationToken)
    {
        await using var command = _database.CreateCommand(_keywordSearch);
        command.Parameters.Add(new() { Value = question });
        command.Parameters.Add(new() { Value = _candidates });

        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }
}

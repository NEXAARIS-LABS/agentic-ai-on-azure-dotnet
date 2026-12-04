using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using AgenticAi.Application.Knowledge;
using Microsoft.Extensions.VectorData;

namespace AgenticAi.Infrastructure.Knowledge;

/// <summary>Fills any store that Microsoft.Extensions.VectorData supports.</summary>
internal class KnowledgeIndex(VectorStoreCollection<Guid, ChunkRecord> collection) : IKnowledgeIndex
{
    private const int PageSize = 1_000;

    public async Task<IReadOnlyDictionary<string, string>> GetDocumentsAsync(CancellationToken cancellationToken)
    {
        await CreateAsync(cancellationToken);
        var first = await GetAllAsync(record => record.Number == 0, cancellationToken);
        return first.ToDictionary(record => record.Source, record => record.DocumentHash);
    }

    public async Task SaveAsync(
        string source, string hash, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken)
    {
        await DeleteAsync(source, cancellationToken);
        if (chunks.Count == 0)
        {
            return;
        }

        var records = chunks.Select((item, number) => new ChunkRecord
        {
            Id = new Guid(Hash(string.Create(CultureInfo.InvariantCulture, $"{source}|{number}")).AsSpan(0, 16)),
            Source = source,
            Number = number,
            Section = item.Chunk.Section,
            Page = item.Chunk.Page,
            Text = item.Chunk.Text,
            ContentHash = Convert.ToHexString(Hash(item.Chunk.Text)),
            Embedding = item.Embedding,
        }).ToList();

        // The document hash is saved last. If this is interrupted, the next run sees an incomplete document.
        await collection.UpsertAsync(records, cancellationToken);
        records[0].DocumentHash = hash;
        await collection.UpsertAsync(records[0], cancellationToken);
    }

    public async Task DeleteAsync(string source, CancellationToken cancellationToken)
    {
        var records = await GetAllAsync(record => record.Source == source, cancellationToken);

        // The first chunk goes last, so that an interrupted deletion is picked up again.
        await collection.DeleteAsync(records.Where(record => record.Number > 0).Select(record => record.Id), cancellationToken);
        await collection.DeleteAsync(records.Where(record => record.Number == 0).Select(record => record.Id), cancellationToken);
    }

    protected virtual Task CreateAsync(CancellationToken cancellationToken) =>
        collection.EnsureCollectionExistsAsync(cancellationToken);

    private async Task<List<ChunkRecord>> GetAllAsync(
        Expression<Func<ChunkRecord, bool>> filter, CancellationToken cancellationToken)
    {
        var records = new List<ChunkRecord>();
        int before;
        do
        {
            before = records.Count;
            var page = new FilteredRecordRetrievalOptions<ChunkRecord>
            {
                Skip = before,
                OrderBy = order => order.Ascending(record => record.Source).Ascending(record => record.Number),
            };
            records.AddRange(await collection.GetAsync(filter, PageSize, page, cancellationToken).ToListAsync(cancellationToken));
        }
        while (records.Count == before + PageSize);

        return records;
    }

    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}

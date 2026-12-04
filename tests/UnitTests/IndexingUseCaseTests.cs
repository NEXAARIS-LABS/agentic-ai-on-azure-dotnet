using System.Text;
using AgenticAi.Application.Knowledge;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AgenticAi.UnitTests;

public sealed class IndexingUseCaseTests : IDisposable
{
    private readonly Dictionary<string, string> _documents = new() { ["a.md"] = "First", ["b.md"] = "Second" };
    private readonly FakeIndex _index = new();
    private readonly FakeEmbeddings _embeddings = new();
    private readonly IndexingOptions _options = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unchanged_documents_are_not_indexed_again()
    {
        Assert.Equal(new IndexingResult(Indexed: 2, Unchanged: 0, Deleted: 0, Failed: 0), await RunAsync());
        var calls = _embeddings.Calls;

        Assert.Equal(new IndexingResult(Indexed: 0, Unchanged: 2, Deleted: 0, Failed: 0), await RunAsync());
        Assert.Equal(calls, _embeddings.Calls);
    }

    [Fact]
    public async Task Changed_documents_are_replaced_and_deleted_ones_are_removed()
    {
        await RunAsync();
        _documents["a.md"] = "Changed";
        _documents.Remove("b.md");

        Assert.Equal(new IndexingResult(Indexed: 1, Unchanged: 0, Deleted: 1, Failed: 0), await RunAsync());
        Assert.Equal(["Changed"], _index.Chunks["a.md"]);
        Assert.DoesNotContain("b.md", _index.Chunks.Keys);
    }

    [Fact]
    public async Task Changed_settings_index_everything_again()
    {
        await RunAsync();
        _options.ChunkLength += 100;

        Assert.Equal(2, (await RunAsync()).Indexed);
    }

    [Fact]
    public async Task A_bad_document_does_not_stop_the_others()
    {
        _documents["a.md"] = FakeExtractor.Unreadable;

        Assert.Equal(new IndexingResult(Indexed: 1, Unchanged: 0, Deleted: 0, Failed: 1), await RunAsync());

        _documents["a.md"] = "Fixed";
        Assert.Equal(new IndexingResult(Indexed: 1, Unchanged: 1, Deleted: 0, Failed: 0), await RunAsync());
    }

    [Fact]
    public async Task Files_that_cannot_be_read_are_skipped()
    {
        _documents["image.png"] = "Picture";

        Assert.Equal(2, (await RunAsync()).Indexed);
        Assert.DoesNotContain("image.png", _index.Chunks.Keys);
    }

    public void Dispose() => _embeddings.Dispose();

    private Task<IndexingResult> RunAsync() => new IndexingUseCase(
        new FakeSource(_documents),
        new FakeExtractor(),
        new StructuredChunking(Options.Create(_options)),
        new Embedder(_embeddings, Options.Create(new EmbeddingOptions { Model = "test" })),
        _index,
        Options.Create(_options),
        Options.Create(new EmbeddingOptions { Model = "test" }),
        NullLogger<IndexingUseCase>.Instance).RunAsync(Cancellation);

    private sealed class FakeSource(Dictionary<string, string> documents) : IDocumentSource
    {
        public IAsyncEnumerable<SourceDocument> ReadAsync(CancellationToken cancellationToken) =>
            documents.Select(item => new SourceDocument(item.Key, Encoding.UTF8.GetBytes(item.Value))).ToAsyncEnumerable();
    }

    private sealed class FakeExtractor : IDocumentExtractor
    {
        public const string Unreadable = "unreadable";

        public bool Supports(string name) => name.EndsWith(".md", StringComparison.Ordinal);

        public Task<IReadOnlyList<DocumentBlock>> ExtractAsync(
            SourceDocument document, CancellationToken cancellationToken)
        {
            var text = Encoding.UTF8.GetString(document.Content.Span);
            return text == Unreadable
                ? throw new InvalidDataException("Damaged file")
                : Task.FromResult<IReadOnlyList<DocumentBlock>>([new DocumentBlock(BlockKind.Text, text)]);
        }
    }

    private sealed class FakeIndex : IKnowledgeIndex
    {
        private readonly Dictionary<string, string> _hashes = [];

        public Dictionary<string, string[]> Chunks { get; } = [];

        public Task<IReadOnlyDictionary<string, string>> GetDocumentsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(_hashes));

        public Task SaveAsync(
            string source, string hash, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken)
        {
            _hashes[source] = hash;
            Chunks[source] = [.. chunks.Select(item => item.Chunk.Text)];
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string source, CancellationToken cancellationToken)
        {
            _hashes.Remove(source);
            Chunks.Remove(source);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmbeddings : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int Calls { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                values.Select(_ => new Embedding<float>(new float[] { 1 }))));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

using System.Runtime.CompilerServices;
using AgenticAi.Application.Knowledge;
using Azure.Storage.Blobs;

namespace AgenticAi.Infrastructure.Documents;

internal sealed class BlobDocumentSource(BlobContainerClient container) : IDocumentSource
{
    public async IAsyncEnumerable<SourceDocument> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            var download = await container.GetBlobClient(blob.Name).DownloadContentAsync(cancellationToken);
            yield return new SourceDocument(blob.Name, download.Value.Content.ToMemory());
        }
    }
}

using Aspire.Hosting.Azure;
using Azure.Storage.Blobs;

namespace AgenticAi.AppHost;

internal static class SampleDocuments
{
    /// <summary>Makes the local blob container match the folders each time the resource starts.</summary>
    public static IResourceBuilder<T> WithSampleDocuments<T>(
        this IResourceBuilder<T> builder, IResourceBuilder<AzureBlobStorageResource> blobs, params string[] folders)
        where T : IResource =>
        builder.OnBeforeResourceStarted(async (_, _, cancellationToken) =>
        {
            var connection = await blobs.Resource.ConnectionStringExpression.GetValueAsync(cancellationToken);
            var container = new BlobContainerClient(connection, "documents");
            await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

            await foreach (var blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
            {
                await container.DeleteBlobAsync(blob.Name, cancellationToken: cancellationToken);
            }

            foreach (var file in folders.SelectMany(Directory.EnumerateFiles))
            {
                await container.GetBlobClient(Path.GetFileName(file)).UploadAsync(file, cancellationToken);
            }
        });
}

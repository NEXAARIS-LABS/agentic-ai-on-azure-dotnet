using System.ClientModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Polly;
using Polly.Retry;

namespace AgenticAi.Infrastructure.Models;

/// <summary>Adds a timeout and retries to any model provider.</summary>
/// <remarks>It retries only until the first piece of the reply arrives, so no text is ever repeated.</remarks>
internal sealed class ResilientChatClient(IChatClient inner, TimeSpan responseTimeout, TimeSpan retryDelay)
    : DelegatingChatClient(inner)
{
    private readonly ResiliencePipeline _retry = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransient),
            MaxRetryAttempts = 3,
            Delay = retryDelay,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
        })
        .Build();

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IAsyncEnumerator<ChatResponseUpdate>? updates = null;

        try
        {
            var hasUpdate = await _retry.ExecuteAsync(
                async _ =>
                {
                    if (updates is not null)
                    {
                        await updates.DisposeAsync();
                    }

                    updates = InnerClient.GetStreamingResponseAsync(messages, options, timeout.Token)
                        .GetAsyncEnumerator(timeout.Token);
                    return await MoveNextAsync(updates);
                },
                cancellationToken);

            while (hasUpdate)
            {
                yield return updates!.Current;
                hasUpdate = await MoveNextAsync(updates);
            }
        }
        finally
        {
            if (updates is not null)
            {
                await updates.DisposeAsync();
            }
        }

        async ValueTask<bool> MoveNextAsync(IAsyncEnumerator<ChatResponseUpdate> source)
        {
            timeout.CancelAfter(responseTimeout);
            try
            {
                return await source.MoveNextAsync();
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The model took too long to respond.", exception);
            }
            finally
            {
                // The clock must not run while the caller is handling an update.
                timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }
    }

    // A timeout is not retried: the model may still be working on the first request.
    private static bool IsTransient(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => IsTransient((int)status),
        ClientResultException { Status: var status } => status == 0 || IsTransient(status),
        _ => false,
    };

    private static bool IsTransient(int status) => status is 408 or 429 or >= 500;
}

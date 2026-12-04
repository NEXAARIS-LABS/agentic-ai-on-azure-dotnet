using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgenticAi.Application.Prompts;
using AgenticAi.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AgenticAi.Application;

public sealed record ConversationSummary(string Title, IReadOnlyList<string> KeyPoints);

/// <summary>Summarises a conversation as a typed record, and asks again if the model's output is invalid.</summary>
public sealed class SummaryUseCase(IChatClient client, IPromptProvider prompts, IOptions<ModelOptions> options)
{
    private const int MaximumPoints = 5;
    private const int MaximumAttempts = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },

        // Quotes are still escaped, so a message can't break out of its JSON string.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ChatResponseFormat Format =
        ChatResponseFormat.ForJsonSchema<ConversationSummary>(Json, "conversation_summary");

    public async Task<ConversationSummary> SummariseAsync(
        Conversation conversation, CancellationToken cancellationToken = default)
    {
        var model = options.Value;
        var prompt = prompts.Render(PromptDefinition.Summary, new Dictionary<string, string>
        {
            ["max_points"] = MaximumPoints.ToString(CultureInfo.InvariantCulture),
        });
        var chatOptions = prompt.CreateOptions(model);
        chatOptions.ResponseFormat = Format;

        var history = TokenBudget.Trim(
            conversation.Messages, model.MaxHistoryTokens, message => JsonSerializer.Serialize(message, Json));
        List<ChatMessage> messages =
        [
            new(ChatRole.System, prompt.Text),
            new(ChatRole.User, JsonSerializer.Serialize(history, Json)),
        ];

        for (var attempt = 1; ; attempt++)
        {
            var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken);
            var (summary, error) = Read(response.Text);
            if (summary is not null)
            {
                return summary;
            }

            if (attempt == MaximumAttempts)
            {
                throw new InvalidDataException($"The model did not return a valid summary. {error}");
            }

            messages.AddRange(response.Messages);
            messages.Add(new(ChatRole.User, $"That summary is not valid. {error} Return the corrected JSON only."));
        }
    }

    private static (ConversationSummary? Summary, string? Error) Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<ConversationSummary>(text, Json) switch
            {
                null => (null, "It is empty."),
                { Title: var title } when string.IsNullOrWhiteSpace(title) => (null, "The title is empty."),
                { KeyPoints.Count: 0 or > MaximumPoints } => (null, $"It needs 1 to {MaximumPoints} key points."),
                { KeyPoints: var points } when points.Any(string.IsNullOrWhiteSpace) => (null, "A key point is empty."),
                var summary => (summary, null),
            };
        }
        catch (JsonException)
        {
            return (null, "It does not match the JSON schema.");
        }
    }
}

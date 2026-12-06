using System.Text.Json.Nodes;
using AgenticAi.Application.Citations;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Agents;

/// <summary>
/// The verifier agent: checks each statement of an answer against the passages and rows it was written from,
/// including every figure. Public, so that its accuracy can be measured on answers with known errors.
/// </summary>
/// <param name="client">The model, without function calling.</param>
public sealed class AnswerVerifier(IChatClient client, IPromptProvider prompts, ModelOptions model)
{
    /// <summary>The statements of an answer, as the quote check splits it. A refusal has none.</summary>
    public static IReadOnlyList<string> Statements(string answer) =>
        [.. QuoteVerifier.Split(answer).Select(part => part.Trim()).Where(CitationUseCase.IsClaim)];

    public async Task<IReadOnlyList<Verdict>> VerifyAsync(
        string question, IReadOnlyList<string> statements, IReadOnlyList<Citation> evidence, CancellationToken cancellationToken)
    {
        if (statements.Count == 0)
        {
            return [];
        }

        var prompt = prompts.Render(PromptDefinition.Verifier, new Dictionary<string, string>());
        var options = prompt.CreateOptions(model);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(AgentTeam.VerdictSchema(statements.Count), "verdicts");

        // The statements and the evidence are data, so they go in as JSON.
        var input = new JsonObject
        {
            ["question"] = question,
            ["statements"] = new JsonArray([.. statements.Select((text, index) => new JsonObject { ["number"] = index + 1, ["text"] = text })]),
            ["evidence"] = Evidence.ToJson(evidence),
        };
        var response = await AgentTeam.CreateAgent(client, AgentTeam.Verifier, options, toolRounds: null).RunAsync(
            [new(ChatRole.System, prompt.Text), new(ChatRole.User, input.ToJsonString(ChatUseCase.Json))],
            cancellationToken: cancellationToken);
        return AgentTeam.ParseVerdicts(response.Text, statements);
    }
}

using System.Text.Json;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Tools;

/// <summary>Runs a data tool, turns its rows into a numbered source, and records the call for the page.</summary>
/// <param name="agent">The agent that calls the tool, shown on the page. Null on the single-agent path.</param>
internal sealed class RecordedTool(AIFunction inner, ChatReply reply, string? agent = null) : DelegatingAIFunction(inner)
{
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var shown = arguments.ToDictionary(argument => argument.Key, argument => argument.Value);
        try
        {
            var result = await base.InvokeCoreAsync(arguments, cancellationToken) as DataToolResult
                ?? throw new InvalidDataException($"The tool {Name} returned an unexpected result.");
            var text = ResultTable.Write(Name, result);
            var source = reply.AddSource(Name, Describe(shown), null, text);
            reply.Record(new ToolCall(Name, shown, result.RowCount, [source], agent));

            // The rows are data in a JSON string, so text in them can't become an instruction.
            // An element rather than a string, so that the client encodes the result only once.
            return JsonSerializer.SerializeToElement(new { source.Number, text }, ChatUseCase.Json);
        }
        catch (DataToolException exception)
        {
            reply.Record(new ToolCall(Name, shown, null, [], agent));
            return $"The tool rejected the request: {exception.Message}";
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            reply.Record(new ToolCall(Name, shown, null, [], agent));
            reply.MarkDataUnavailable();
            return "The data is unavailable right now.";
        }
    }

    private static string Describe(Dictionary<string, object?> arguments) =>
        string.Join(", ", arguments.Where(argument => argument.Value is not null).Select(argument => $"{argument.Key}: {argument.Value}"));
}

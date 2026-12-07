using System.Text.Json;
using Microsoft.Extensions.AI;

namespace AgenticAi.Application.Tools;

/// <summary>
/// Runs a data tool, turns its rows into a numbered source, and records the call for the page and the audit trail.
/// </summary>
/// <param name="agent">The agent that calls the tool, shown on the page. Null on the single-agent path.</param>
internal sealed class RecordedTool(AIFunction inner, ChatReply reply, ToolContext context, string? agent = null) : DelegatingAIFunction(inner)
{
    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var shown = arguments.ToDictionary(argument => argument.Key, argument => argument.Value);

        // A data tool is only offered to a user who may use it. Checked again here, so that no path can get round it.
        if (!context.User.MayUseData)
        {
            context.Record(Name, null, ToolOutcome.Refused);
            reply.Record(new ToolCall(Name, shown, null, [], agent));
            return "This tool isn't available to you.";
        }

        try
        {
            var result = await base.InvokeCoreAsync(arguments, cancellationToken) as DataToolResult
                ?? throw new InvalidDataException($"The tool {Name} returned an unexpected result.");
            var text = ResultTable.Write(Name, result);
            var source = reply.AddSource(Name, Describe(shown), null, text);
            reply.Record(new ToolCall(Name, shown, result.RowCount, [source], agent));
            context.Record(Name, result.RowCount, ToolOutcome.Succeeded);

            // The rows are data in a JSON string, so text in them can't become an instruction.
            // An element rather than a string, so that the client encodes the result only once.
            return JsonSerializer.SerializeToElement(new { source.Number, text }, ChatUseCase.Json);
        }
        catch (DataToolException exception)
        {
            context.Record(Name, null, ToolOutcome.Failed);
            reply.Record(new ToolCall(Name, shown, null, [], agent));
            return $"The tool rejected the request: {exception.Message}";
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            context.Record(Name, null, ToolOutcome.Failed);
            reply.Record(new ToolCall(Name, shown, null, [], agent));
            reply.MarkDataUnavailable();
            return "The data is unavailable right now.";
        }
    }

    private static string Describe(Dictionary<string, object?> arguments) =>
        string.Join(", ", arguments.Where(argument => argument.Value is not null).Select(argument => $"{argument.Key}: {argument.Value}"));
}

using System.Text.Json;
using AgenticAi.Application.Safety;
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
        if (!await context.QuestionPassedAsync())
        {
            return GuardReply.Refusal;
        }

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
            result = await WithholdFlaggedRowsAsync(result, cancellationToken);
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

    // A row whose text tries to instruct the model, such as a ticket subject a customer wrote, is kept from it. The
    // page says how many rows of which tool were withheld. Only the text cells are checked.
    private async Task<DataToolResult> WithholdFlaggedRowsAsync(DataToolResult result, CancellationToken cancellationToken)
    {
        var texts = result.Rows.Select(row => string.Join("\n", row.Values
            .Where(cell => cell.ValueKind is JsonValueKind.String)
            .Select(cell => cell.GetString()))).ToList();
        var checkedRows = texts.Select((text, index) => (text, index)).Where(pair => pair.text.Length > 0).ToList();
        var verdicts = await context.Checks.CheckEachSafelyAsync(
            GuardTarget.RetrievedText,
            [.. checkedRows.Select(pair => pair.text)],
            [.. checkedRows.Select(pair => Name)],
            reply.GuardLog,
            cancellationToken);
        var blocked = checkedRows.Where((_, position) => verdicts[position].IsBlocked).Select(pair => pair.index).ToHashSet();
        if (blocked.Count == 0)
        {
            return result;
        }

        var category = verdicts.First(verdict => verdict.IsBlocked).Category;
        reply.Add(new WithheldPart(Name, blocked.Count, category));
        return result with
        {
            Rows = [.. result.Rows.Where((_, index) => !blocked.Contains(index))],
            RowCount = result.RowCount - blocked.Count,
        };
    }

    private static string Describe(Dictionary<string, object?> arguments) =>
        string.Join(", ", arguments.Where(argument => argument.Value is not null).Select(argument => $"{argument.Key}: {argument.Value}"));
}

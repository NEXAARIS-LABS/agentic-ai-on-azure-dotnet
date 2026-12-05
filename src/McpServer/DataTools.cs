using System.Diagnostics;
using System.Reflection;
using AgenticAi.Application.BusinessData;
using AgenticAi.Application.Prompts;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace AgenticAi.McpServer;

/// <summary>The read-only tools. Names, descriptions and parameter descriptions come from prompts/tools.</summary>
internal static class DataTools
{
    public static IServiceCollection AddDataTools(this IServiceCollection services)
    {
        Add(services, "find_customer", data =>
            (string name, CancellationToken cancellationToken) => data.FindCustomerAsync(name, cancellationToken));
        Add(services, "list_orders", data =>
            (string customer_name, CancellationToken cancellationToken) => data.ListOrdersAsync(customer_name, cancellationToken));
        Add(services, "list_tickets", data =>
            (string? status = null, string? customer_name = null, CancellationToken cancellationToken = default) =>
                data.ListTicketsAsync(status, customer_name, cancellationToken));
        Add(services, "ticket_summary", data =>
            (CancellationToken cancellationToken) => data.CountTicketsAsync(cancellationToken));
        return services;
    }

    private static void Add(IServiceCollection services, string name, Func<BusinessDataUseCase, Delegate> create) =>
        services.AddSingleton(provider =>
        {
            var description = provider.GetRequiredService<IToolDescriptions>().Find(name);
            var method = create(provider.GetRequiredService<BusinessDataUseCase>());
            CheckParameters(description, method.Method);

            var function = AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
            {
                Name = description.Name,
                Description = description.Description,
                JsonSchemaCreateOptions = new AIJsonSchemaCreateOptions
                {
                    ParameterDescriptionProvider = parameter => description.Parameters.GetValueOrDefault(parameter.Name ?? ""),
                },
            });
            return McpServerTool.Create(
                new VersionedTool(function, description.Version),
                new McpServerToolCreateOptions
                {
                    ReadOnly = true,
                    Destructive = false,
                    Idempotent = true,
                    OpenWorld = false,
                    UseStructuredContent = true,
                });
        });

    // Every parameter the model sees needs a description, and every description needs a parameter.
    private static void CheckParameters(ToolDescription description, MethodInfo method)
    {
        var parameters = method.GetParameters()
            .Where(parameter => parameter.ParameterType != typeof(CancellationToken))
            .Select(parameter => parameter.Name!)
            .ToHashSet();
        if (!parameters.SetEquals(description.Parameters.Keys))
        {
            throw new InvalidDataException(
                $"The parameters of '{description.Name}' ({string.Join(", ", parameters)}) don't match its description file.");
        }
    }

    /// <summary>Records the version of the description in the trace, and turns invalid input into a message for the model.</summary>
    private sealed class VersionedTool(AIFunction inner, string version) : DelegatingAIFunction(inner)
    {
        protected override async ValueTask<object?> InvokeCoreAsync(
            AIFunctionArguments arguments, CancellationToken cancellationToken)
        {
            Activity.Current?.SetTag("agenticai.tool.version", version);
            try
            {
                return await base.InvokeCoreAsync(arguments, cancellationToken);
            }
            catch (ArgumentException exception)
            {
                throw new McpException(exception.Message);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // A failure behind the tool, such as Data API builder being down, isn't the model's mistake. A protocol
                // error lets the client tell it apart from invalid input, which comes back as a tool error.
                throw new McpProtocolException("The data is unavailable.", exception, McpErrorCode.InternalError);
            }
        }
    }
}

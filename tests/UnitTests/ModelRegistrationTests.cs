using AgenticAi.Infrastructure.Models;
using Microsoft.Extensions.AI;

namespace AgenticAi.UnitTests;

/// <summary>The settings the Foundry client adds to each request.</summary>
public class ModelRegistrationTests
{
    [Fact]
    public void Asks_for_the_configured_reasoning_effort()
    {
        var options = new ChatOptions();

        ModelRegistration.WithReasoning(options, ReasoningEffort.Low);

        Assert.Equal(ReasoningEffort.Low, options.Reasoning?.Effort);
    }

    [Fact]
    public void Leaves_the_models_default_when_none_is_configured()
    {
        var options = new ChatOptions();

        ModelRegistration.WithReasoning(options, null);

        Assert.Null(options.Reasoning);
    }

    [Fact]
    public void Keeps_an_effort_the_request_chose_and_never_changes_the_callers_options()
    {
        var chosen = new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High } };
        var callers = new ReasoningOptions { Output = ReasoningOutput.None };
        var unset = new ChatOptions { Reasoning = callers };

        ModelRegistration.WithReasoning(chosen, ReasoningEffort.Low);
        ModelRegistration.WithReasoning(unset, ReasoningEffort.Low);

        Assert.Equal(ReasoningEffort.High, chosen.Reasoning?.Effort);
        Assert.Equal((ReasoningEffort.Low, ReasoningOutput.None), (unset.Reasoning?.Effort, unset.Reasoning?.Output));
        Assert.Null(callers.Effort);
    }
}

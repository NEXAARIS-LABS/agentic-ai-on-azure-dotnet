namespace AgenticAi.IntegrationTests;

/// <summary>
/// Tests that listen for every trace in the process. They run on their own, so that other tests' runs don't add spans.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RunsAlone
{
    public const string Name = "Traces";
}

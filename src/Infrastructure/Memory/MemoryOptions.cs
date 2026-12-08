using System.ComponentModel.DataAnnotations;

namespace AgenticAi.Infrastructure.Memory;

public enum MemoryStore
{
    /// <summary>Cosmos DB: the emulator locally, Azure Cosmos DB with Entra ID in Azure.</summary>
    Cosmos,

    /// <summary>Held in the API's memory and lost when it stops. For tests.</summary>
    InMemory,
}

/// <summary>Where conversation memory and run checkpoints are kept, and for how long.</summary>
public sealed class MemoryOptions
{
    public const string Section = "Memory";

    public MemoryStore Store { get; set; } = MemoryStore.Cosmos;

    [Required]
    public string Database { get; set; } = "agents";

    [Required]
    public string Conversations { get; set; } = "conversations";

    [Required]
    public string Checkpoints { get; set; } = "checkpoints";

    /// <summary>The tokens each user has used each day, for the daily budget.</summary>
    [Required]
    public string Usage { get; set; } = "usage";

    /// <summary>The requests each user has made each minute, for the rate limit.</summary>
    [Required]
    public string Limits { get; set; } = "limits";

    /// <summary>How long a conversation is remembered after its latest turn.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00")]
    public TimeSpan ConversationLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How long a checkpoint is kept if its run never completes.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan CheckpointLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a run's lease lasts without being renewed. The instance running it renews it every third of this, so
    /// a lease left by an instance that stopped expires within this time and the run can be resumed elsewhere.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:03", "00:10:00")]
    public TimeSpan RunLeaseLifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The most turns read back for a conversation. The token budget trims them further.</summary>
    [Range(1, 100)]
    public int MaxTurns { get; set; } = 20;
}

using System.ComponentModel.DataAnnotations;

namespace AgenticAi.ApiService;

/// <summary>How much each user may ask. API Management adds its own limits in front of the API.</summary>
internal sealed class UsageLimits
{
    public const string Section = "Limits";

    public const string Policy = "questions";

    /// <summary>
    /// Questions, resumes and summaries a user may send in each minute, in UTC. Shared by every API instance.
    /// </summary>
    [Range(1, 1_000)]
    public int QuestionsPerMinute { get; set; } = 10;

    /// <summary>Model tokens a user's questions may use in a day, in UTC. Shared by every API instance.</summary>
    [Range(1_000, 100_000_000)]
    public long DailyTokens { get; set; } = 500_000;
}

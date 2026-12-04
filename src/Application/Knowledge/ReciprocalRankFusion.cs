namespace AgenticAi.Application.Knowledge;

public static class ReciprocalRankFusion
{
    // The usual constant. It stops one first place from outweighing good places in both lists.
    private const double Constant = 60;

    /// <summary>Merges ranked lists of ids. An id that ranks well in several lists comes first.</summary>
    public static IReadOnlyList<TId> Fuse<TId>(int top, params IReadOnlyList<TId>[] rankings)
        where TId : notnull =>
        [
            .. rankings
                .SelectMany(ranking => ranking.Select((id, index) => (Id: id, Score: 1 / (Constant + index + 1))))
                .GroupBy(item => item.Id)
                .OrderByDescending(group => group.Sum(item => item.Score))
                .Take(top)
                .Select(group => group.Key),
        ];
}

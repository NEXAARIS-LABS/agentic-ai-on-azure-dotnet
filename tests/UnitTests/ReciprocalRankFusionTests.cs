using AgenticAi.Application.Knowledge;

namespace AgenticAi.UnitTests;

public class ReciprocalRankFusionTests
{
    [Fact]
    public void An_id_in_both_lists_beats_one_that_is_first_in_a_single_list()
    {
        Assert.Equal(["b", "a", "c"], ReciprocalRankFusion.Fuse(3, ["a", "b"], ["c", "b"]));
    }

    [Fact]
    public void Returns_only_as_many_as_asked_for()
    {
        Assert.Equal(["a"], ReciprocalRankFusion.Fuse(1, ["a", "b"], ["a", "c"]));
    }

    [Fact]
    public void Works_when_one_list_is_empty()
    {
        Assert.Equal(["a", "b"], ReciprocalRankFusion.Fuse(5, ["a", "b"], []));
    }
}

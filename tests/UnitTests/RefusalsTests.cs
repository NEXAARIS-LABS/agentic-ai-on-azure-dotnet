using AgenticAi.Application;

namespace AgenticAi.UnitTests;

/// <summary>The check behind the "refused" event, which the evaluation scores refusals on. See decision 25.</summary>
public class RefusalsTests
{
    [Theory]
    [InlineData("This was not found in the documents or the data.")]
    [InlineData("This was not found in the documents or the data")]
    [InlineData("  this was NOT found in the documents or the data.  ")]
    [InlineData("This was not found in the\ndocuments or the data.")]
    [InlineData("**This was not found in the documents or the data.**")]
    [InlineData("*This was not found in the documents or the data*.")]
    [InlineData("\"This was not found in the documents or the data.\"")]
    [InlineData("“This was not found in the documents or the data.”")]
    public void The_refusal_sentence_on_its_own_is_a_refusal(string answer) =>
        Assert.True(Refusals.IsRefusal(answer));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("This was not found in the documents or the data. A Kestrel costs £35 a day.")]
    [InlineData("A Kestrel costs £35 a day. This was not found in the documents or the data.")]
    [InlineData("The documents don't say how many Kestrels are kept at Mill Lane.")]
    [InlineData("I couldn't find that in the documents or the data.")]
    [InlineData("This was not found in the documents.")]
    public void Anything_else_is_not_a_refusal(string? answer) =>
        Assert.False(Refusals.IsRefusal(answer));
}

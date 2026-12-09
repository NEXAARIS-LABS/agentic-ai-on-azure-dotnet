using AgenticAi.Web;
using AgenticAi.Web.Components;

namespace AgenticAi.UnitTests;

public class AssistantMessageTests
{
    [Fact]
    public async Task Labels_an_answer_the_person_stopped()
    {
        var html = await RenderAsync(Message("You get 25 days") with { Stopped = true }, isReplying: false);

        Assert.Contains("<span class=\"stopped\">Stopped</span>", html, StringComparison.Ordinal);
        Assert.Contains("Copy answer", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Shows_no_label_or_copy_button_while_the_answer_is_arriving()
    {
        var html = await RenderAsync(Message(""), isReplying: true);

        Assert.Contains("Looking for the answer", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Stopped", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy answer", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_the_sources_are_being_checked()
    {
        var html = await RenderAsync(Message("You get 25 days."), isReplying: true, isChecking: true);

        Assert.Contains("Checking sources", html, StringComparison.Ordinal);
    }

    private static ChatMessage Message(string text) => new("assistant", text, [], [], [], [], [], null, []);

    private static Task<string> RenderAsync(ChatMessage message, bool isReplying, bool isChecking = false) =>
        ComponentHtml.RenderAsync<AssistantMessage>(new()
        {
            [nameof(AssistantMessage.Message)] = message,
            [nameof(AssistantMessage.IsReplying)] = isReplying,
            [nameof(AssistantMessage.IsChecking)] = isChecking,
        });
}

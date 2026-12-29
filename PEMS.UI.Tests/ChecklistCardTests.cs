using PEMS.UI.Components;

namespace PEMS.UI.Tests;

public sealed class ChecklistCardTests
{
    [Fact]
    public void Renders_Done_And_Pending_Items_With_Progress_And_Action()
    {
        var html = UiTestRenderer.Html<PemsChecklistCard>(new ChecklistCardOptions
        {
            Id = "moc-closure",
            Variant = "minimal",
            Title = "Closure checklist",
            Items =
            [
                new ChecklistItem { Label = "Documents updated", Done = true, StatusText = "Done" },
                new ChecklistItem { Label = "Training completed", Done = false, StatusText = "Pending", ActionHref = "/f/moc-mark-training-completed", ActionLabel = "Mark done" }
            ]
        });

        Assert.Contains("Closure checklist", html);
        Assert.Contains("1/2", html);
        Assert.Contains("data-pems-variant=\"minimal\"", html);
        Assert.Contains("/f/moc-mark-training-completed", html);
        Assert.Contains("pems-checklist-card__action", html);
    }
}

using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (ERP round 1, e06): the <c>text:</c> source of action.steps, a line composed from the posted values and the earlier steps. Pure.</summary>
public sealed class StepTextsTests
{
    private static readonly Dictionary<string, string?> Posted = new() { ["quantity"] = "12.5", ["empty"] = null };
    private static readonly Dictionary<string, string?> Returned = new() { ["batch.batch-number"] = "PB-2026-00001", ["batch.id"] = "7" };

    [Fact]
    public void A_text_source_fills_posted_values_and_step_values()
        => Assert.Equal("12.5 into batch PB-2026-00001 (#7)", StepTexts.Compose("text:{quantity} into batch {batch.batch-number} (#{batch.id})", Posted, Returned));

    [Fact]
    public void A_missing_value_reads_empty_and_other_braces_stay()
        => Assert.Equal("[] [] {1}", StepTexts.Compose("text:[{empty}] [{other.key}] {1}", Posted, Returned));

    [Fact]
    public void The_steps_a_text_reads_are_named_once()
        => Assert.Equal(new[] { "batch", "run" }, StepTexts.Steps("text:{batch.id} {quantity} {run.status} {batch.batch-number}"));

    [Theory]
    [InlineData("text:x", true)]
    [InlineData("text:", false)]
    [InlineData("field:x", false)]
    public void Only_a_text_with_content_is_a_text_source(string source, bool expected)
        => Assert.Equal(expected, StepTexts.Is(source) && StepTexts.Fits(source));
}

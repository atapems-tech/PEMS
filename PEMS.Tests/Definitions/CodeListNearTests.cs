using PEMS.Application.Numbering;

namespace PEMS.Tests.Definitions;

/// <summary>The one <c>near</c> predicate of the code-list matcher and of the staged import's loose match: a row with no code or no name is not a match of everything.</summary>
public sealed class CodeListNearTests
{
    [Theory]
    [InlineData("MEC", "Mechanical", "mec-01", true)]        // the text starts with the code
    [InlineData("EL", "Electrical", "electrical works", true)]   // the text holds the name
    [InlineData("CV", "Civil", "ci", true)]                   // the name holds the text
    [InlineData("", "Civil", "anything", false)]              // no code: it starts every text
    [InlineData("MEC", "", "anything", false)]                // no name: every text holds it
    [InlineData(null, null, "anything", false)]
    [InlineData("MEC", "Mechanical", "  ", false)]
    [InlineData("MEC", "Mechanical", null, false)]
    public void Near(string? code, string? name, string? text, bool expected) => Assert.Equal(expected, CodeListSteps.Near(code, name, text));
}

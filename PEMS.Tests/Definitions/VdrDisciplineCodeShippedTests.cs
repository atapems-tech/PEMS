using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250: the discipline code of a VDR item is stored trimmed and in capitals, so one discipline has one code.</summary>
public sealed class VdrDisciplineCodeShippedTests
{
    [Fact]
    public void The_discipline_code_is_stored_trimmed_and_in_capitals()
        => Assert.Equal("ME-1", RecordValues.Convert(ModelRecords.Parse("vdr", "item", ShippedDefinitions.Payload("model", "vdr.item")).Field("discipline-code")!, " me-1 ", null));
}

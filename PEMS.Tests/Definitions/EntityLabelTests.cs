using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The label template of a lookup (SCRUM-1054).</summary>
public sealed class EntityLabelTests
{
    [Fact]
    public void A_label_is_a_property_or_a_template_whose_empty_parts_drop_with_their_joining_text()
    {
        string Show(string label, Dictionary<string, string?> row) => EntityLabel.Format(label, f => row.GetValueOrDefault(f));
        var unit = new Dictionary<string, string?> { ["Code"] = "KG", ["Name"] = "Kilogram", ["Description"] = "Mass" };
        Assert.Equal("Kilogram", Show("Name", unit));                                                   // a property name, as before
        Assert.Equal("KG - Kilogram", Show("{Code} - {Name}", unit));
        Assert.Equal("Kilogram", Show("{Code} - {Name}", new() { ["Code"] = "", ["Name"] = "Kilogram" }));   // no code: the code and its " - " go
        Assert.Equal("KG", Show("{Code} - {Name}", new() { ["Code"] = "KG" }));
        Assert.Equal("Kilogram", Show("{Name} ({Code})", new() { ["Name"] = "Kilogram" }));              // the closing text belongs to the last part
        Assert.Equal("KG Mass", Show("{Code} {Name} {Description}", new() { ["Code"] = "KG", ["Description"] = "Mass" }));
        Assert.Equal("", Show("{Code} - {Name}", new()));
        Assert.Equal(["Code", "Name"], EntityLabel.Fields("{Code} - {Name} ({Code})"));
        Assert.Equal(["Name"], EntityLabel.Fields("Name"));
        Assert.True(EntityLabel.IsWellFormed("{Code} - {Name}"));
        Assert.True(EntityLabel.IsWellFormed("Name"));
        Assert.False(EntityLabel.IsWellFormed("{Code"));
        Assert.False(EntityLabel.IsWellFormed("{}"));
        Assert.False(EntityLabel.IsWellFormed(" "));
    }
}

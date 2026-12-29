using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-766: the rules of an add-only list on the shipped lists that need them: <c>onlyEmpty</c>, <c>fillEmpty</c>, <c>name</c> and <c>aliases</c>.</summary>
public sealed class ReferenceTableAddOnlyTests
{
    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("reftable-" + Guid.NewGuid());

    [Fact]
    public async Task OnlyEmpty_adds_the_rows_to_an_empty_table_and_never_again()
    {
        var db = Db();
        Assert.Equal(12, (await ReferenceDataCatalog.ApplyAsync(db, "organization-departments")).Inserted);
        Assert.Equal(new[] { "CMMS", "ENG" }, await db.Departments.Where(d => d.OrganizationDomain == d.Name).Select(d => d.Code).OrderBy(c => c).ToListAsync());
        db.Departments.Remove(await db.Departments.SingleAsync(d => d.Code == "HR"));
        await db.SaveChangesAsync();
        Assert.Equal(0, (await ReferenceDataCatalog.ApplyAsync(db, "organization-departments")).Inserted);
    }

    [Theory]
    [InlineData("Field", "Operations", 0, 0)]   // another department is of the domain
    [InlineData("operations", null, 0, 1)]      // the department is there without its domain
    [InlineData("Field", null, 1, 0)]
    public async Task FillEmpty_and_whenNone_give_the_domain_to_the_department_of_that_name_or_add_it(string name, string? domain, int added, int filled)
    {
        var db = Db();
        db.Departments.Add(new Department { Code = "X", Name = name, OrganizationDomain = domain });
        await db.SaveChangesAsync();
        var result = await ReferenceDataCatalog.ApplyAsync(db, "organization-operations");
        Assert.Equal((added, filled), (result.Inserted, result.Updated));
        Assert.Equal(1, await db.Departments.CountAsync(d => d.OrganizationDomain == "Operations"));
    }

    [Fact]
    public async Task Name_and_aliases_find_a_row_under_another_code()
    {
        var db = Db();
        db.Disciplines.AddRange(new Discipline { Code = "EL", Name = "Electrical" }, new Discipline { Code = "FG", Name = "Fire/Gas" }, new Discipline { Code = "X1", Name = "Tubes", ImportAliases = "tube, pip" });
        await db.SaveChangesAsync();
        Assert.Equal(11, (await ReferenceDataCatalog.ApplyAsync(db, "organization-disciplines")).Inserted);
        Assert.False(await db.Disciplines.AnyAsync(d => d.Code == "ELEC" || d.Code == "FIRE" || d.Code == "PIP"));
    }

    [Fact]
    public async Task FillEmpty_gives_a_parent_of_the_same_list_and_keeps_one_somebody_chose()
    {
        var db = Db();
        var ours = new EquipmentClass { Code = "OURS", Name = "Ours" };
        db.Set<EquipmentClass>().Add(ours);
        await db.SaveChangesAsync();
        db.Set<EquipmentClass>().AddRange(new EquipmentClass { Code = "FAN", Name = "Fan", ParentEquipmentClassId = ours.EquipmentClassId }, new EquipmentClass { Code = "BLOWER", Name = "Blower" });
        await db.SaveChangesAsync();
        Assert.Equal(68, (await ReferenceDataCatalog.ApplyAsync(db, "maintenance-equipment-classes")).Inserted);
        string? Parent(string code) => db.Set<EquipmentClass>().Single(c => c.Code == code).ParentEquipmentClassId is { } id ? db.Set<EquipmentClass>().Single(c => c.EquipmentClassId == id).Code : null;
        Assert.Equal(("OURS", "ROTATING_EQUIPMENT", "PUMP", null), (Parent("FAN"), Parent("BLOWER"), Parent("PUMP_CENT"), Parent("PIPING")));
        var again = await ReferenceDataCatalog.ApplyAsync(db, "maintenance-equipment-classes");
        Assert.Equal((0, 0), (again.Inserted, again.Updated));
    }
}

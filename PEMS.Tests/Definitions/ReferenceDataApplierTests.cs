using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-803: the applier writes a shipped list into its lookup table by the update rule. Clean install gives exactly the rows of the old seeder; a customer's edit survives an update; a row the product stopped
/// shipping is retired, never deleted; a row that exists with the shipped values is adopted.
/// </summary>
public sealed class ReferenceDataApplierTests
{
    private static PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory("refdata-" + Guid.NewGuid());

    private static string Uom(params (string Code, string Name)[] rows)
        => "{ \"list\": \"material-uom\", \"owner\": \"platform\", \"rows\": [" + string.Join(",", rows.Select(r => $"{{ \"key\": \"{r.Code}\", \"values\": {{ \"name\": \"{r.Name}\" }} }}")) + "] }";

    private static ReferenceListBinding<MaterialUOM> Binding => new("material-uom", nameof(MaterialUOM.Code), nameof(MaterialUOM.IsActive), e => e.CreatedDate = DateTime.Now);

    public static IEnumerable<object[]> Lists() => ReferenceDataCatalog.ListKeys.Select(l => new object[] { l });

    [Fact]
    public void The_shipped_lists_name_their_table_and_follow_the_lists_they_name()   // SCRUM-1348: before, a table of C# lines per list
    {
        var keys = ReferenceDataCatalog.ListKeys.ToList();
        Assert.Equal(24, keys.Count);
        Assert.True(keys.IndexOf("maintenance-activities") > keys.IndexOf("maintenance-groups"));
        Assert.True(keys.IndexOf("maintenance-activities") > keys.IndexOf("standard-reference"));
        Assert.True(keys.IndexOf("maintenance-pm-templates") > keys.IndexOf("maintenance-type"));
        Assert.True(keys.IndexOf("organization-operations") > keys.IndexOf("organization-departments"));   // the operations department is looked for after the first departments
        Assert.True(keys.IndexOf("maintenance-mode-causes") > keys.IndexOf("maintenance-failure-modes"));
    }

    [Fact]
    public async Task A_list_that_moved_to_its_module_is_not_written_a_second_time()   // SCRUM-1497: the lists of the platform stand in their modules
    {
        PublishedDefinition List(string key, string payload) => new("reference-data", key, "core", 1, payload, "", "{}");
        const string Changed = """
            { "lists": [ { "key": "material-uom", "list": "material-uom", "owner": "platform", "rows": [ { "key": "KG", "values": { "name": "Mine" } } ] } ] }
            """;
        var kept = ReferenceDataCatalog.Effective([List("material-uom", ReferenceDataCatalog.LoadPayload("material-uom")), List("platform-reference-data", Changed)]);
        Assert.Contains("Mine", Assert.Single(kept).PayloadJson, StringComparison.Ordinal);   // the lists a customer changed stay theirs

        await using var db = Db();
        await ReferenceDataCatalog.ApplyAsync(db, "material-uom");
        Assert.Equal(await db.MaterialUOMs.CountAsync(), await db.ReferenceDataRowStates.CountAsync(s => s.ListKey == "material-uom"));   // the key as before
    }

    [Fact]
    public async Task SCRUM_1348_an_add_only_list_adds_what_is_missing_and_never_touches_a_stored_row()
    {
        var db = Db();
        db.Warehouses.Add(new Warehouse { Code = "wh-el", Name = "Ours", IsActive = false });
        await db.SaveChangesAsync();
        Assert.Equal(8, (await ReferenceDataCatalog.ApplyAsync(db, "warehouse-warehouses")).Inserted);
        Assert.Equal(0, (await ReferenceDataCatalog.ApplyAsync(db, "warehouse-warehouses")).Inserted);
        var ours = await db.Warehouses.SingleAsync(w => w.Code == "wh-el");
        Assert.Equal(("Ours", false), (ours.Name, ours.IsActive));
        Assert.Empty(await db.ReferenceDataRowStates.ToListAsync());   // the rows are the customer's from the first day
        db.Warehouses.Remove(await db.Warehouses.SingleAsync(w => w.Code == "WH-GEN"));
        await db.SaveChangesAsync();
        Assert.Equal(1, (await ReferenceDataCatalog.ApplyAsync(db, "warehouse-warehouses")).Inserted);   // as the old seeder: a missing one is added again
    }

    [Fact]
    public async Task SCRUM_1348_whenNone_adds_the_rows_of_a_discipline_only_while_it_has_none()
    {
        var db = Db();
        db.Disciplines.AddRange(new Discipline { DisciplineId = 3, Code = "MECH", Name = "Mechanical", IsActive = true }, new Discipline { DisciplineId = 4, Code = "ELEC", Name = "Electrical", IsActive = true },
            new Discipline { DisciplineId = 5, Code = "CIV", Name = "Civil", IsActive = false });
        db.MaintenanceRoles.Add(new MaintenanceRole { DisciplineId = 4, Name = "Our electrician" });
        await db.SaveChangesAsync();
        var offered = await ReferenceDataCatalog.ApplyAsync(db, "maintenance-roles");
        Assert.True(offered.AddOnly);   // SCRUM-1420: what it cannot offer is a note
        Assert.Contains("instrumentation-technician: disciplineId 'Instrumentation'", offered.Unresolved);
        Assert.Equal(3, offered.Inserted);   // Electrical has one, Civil is switched off, Instrumentation does not exist
        var lead = await db.MaintenanceRoles.SingleAsync(r => r.IsCrewLeadRole);
        Assert.Equal(("Mechanical Crew Leader", "Lead", 3, true), (lead.Name, lead.Level, lead.DisciplineId, lead.IsActive));
    }

    [Fact]
    public async Task SCRUM_1348_an_alias_names_the_row_an_optional_code_may_miss_and_links_take_the_known_codes()
    {
        var db = Db();
        db.Disciplines.Add(new Discipline { DisciplineId = 3, Code = "ME", Name = "Mechanical", ImportAliases = "MEC, MECH", IsActive = true });
        db.EquipmentClasses.Add(new EquipmentClass { EquipmentClassId = 9, Code = "PUMP_CENT", Name = "Pump" });
        await db.SaveChangesAsync();
        await ReferenceDataCatalog.ApplyAsync(db, "maintenance-groups");
        Assert.Equal(3, (await db.MaintenanceGroups.SingleAsync(g => g.Code == "MECH-ROT")).DisciplineId);
        await ReferenceDataCatalog.ApplyAsync(db, "maintenance-activities");
        var activity = await db.MaintenanceActivities.Include(a => a.ApplicableEquipmentClasses).Include(a => a.ApplicableStandardReferences).SingleAsync(a => a.Code == "ACT_VIBRATION_MEASUREMENT");
        Assert.Equal(((int?)null, true, 9), (activity.MaintenanceTypeId, activity.IsSystemDefault, Assert.Single(activity.ApplicableEquipmentClasses).EquipmentClassId));   // no such type here: left empty
        Assert.Empty(activity.ApplicableStandardReferences);
        Assert.Equal(1, await db.EquipmentClasses.CountAsync());
        await ReferenceDataCatalog.ApplyAsync(db, "maintenance-pm-templates");
        Assert.Equal("PMT_PUMP_CENT_MONTHLY", (await db.PMTemplates.SingleAsync()).Code);   // the class of the others is not there: no template
    }

    [Theory]
    [InlineData("{ \"entity\": \"Warehouse\" }")]                                                          // neither key nor matchBy
    [InlineData("{ \"entity\": \"Warehouse\", \"key\": \"Code\", \"whenNone\": \"name\" }")]             // whenNone without addOnly
    [InlineData("{ \"entity\": \"Warehouse\", \"key\": \"Code\", \"colour\": \"red\" }")]
    [InlineData("{ \"entity\": \"Warehouse\", \"key\": \"Code\", \"lookups\": { \"a\": { \"code\": \"Code\" } } }")]   // a target without its entity
    public void SCRUM_1348_a_table_that_does_not_say_where_its_rows_live_is_refused(string table)
        => Assert.NotEmpty(new PEMS.Application.Definitions.ReferenceDataPart().Validate(
            $"{{ \"list\": \"x\", \"owner\": \"platform\", \"table\": {table}, \"rows\": [ {{ \"key\": \"A\", \"values\": {{ \"name\": \"A\" }} }} ] }}", new PEMS.Application.Definitions.DefinitionLimits()));

    // SCRUM-1147: a table with no key column, matched by a natural key (Name and LetterType); the list only adds
    private static string Templates(params (string Key, string Name, string Subject)[] rows)
        => "{ \"list\": \"letter-template\", \"owner\": \"application\", \"rows\": [" + string.Join(",", rows.Select(r => $"{{ \"key\": \"{r.Key}\", \"values\": {{ \"name\": \"{r.Name}\", \"letterType\": \"Internal\", \"subject\": \"{r.Subject}\", \"isActive\": true }} }}")) + "] }";

    private static ReferenceListBinding<LetterTemplate> ByName => new("letter-template", null, nameof(LetterTemplate.IsActive), null, [nameof(LetterTemplate.Name), nameof(LetterTemplate.LetterType)]);

    [Fact]
    public async Task A_list_matched_by_a_natural_key_adds_once_and_never_brings_back_what_the_customer_changed()
    {
        var db = Db();
        db.LetterTemplates.AddRange(
            new LetterTemplate { Name = "Request", LetterType = "Internal", Subject = "Req", IsActive = true },        // the old seeder's row, same values: adopted
            new LetterTemplate { Name = "Notice", LetterType = "Internal", Subject = "Mine", IsActive = true },       // edited before the move: reported, not written
            new LetterTemplate { Name = "Request", LetterType = "Outgoing", Subject = "Other", IsActive = true });    // another letter type: not the shipped row
        await db.SaveChangesAsync();
        var payload = Templates(("request", "Request", "Req"), ("notice", "Notice", "Note"), ("report", "Report", "Rep"));

        var first = await new ReferenceDataApplier(db).ApplyAsync(payload, ByName);
        Assert.Equal((1, 0, 1), (first.Inserted, first.Updated, first.Adopted));
        Assert.Equal(["notice: subject"], first.UpstreamChanged);
        Assert.Equal(4, await db.LetterTemplates.CountAsync());
        Assert.Equal("Rep", (await db.LetterTemplates.SingleAsync(t => t.Name == "Report")).Subject);

        // the customer switches one off, renames one and deletes one: nothing comes back and nothing is written
        (await db.LetterTemplates.SingleAsync(t => t.Name == "Request" && t.LetterType == "Internal")).IsActive = false;
        (await db.LetterTemplates.SingleAsync(t => t.Name == "Report")).Name = "Weekly report";
        await db.SaveChangesAsync();
        var again = await new ReferenceDataApplier(db).ApplyAsync(Templates(("request", "Request", "Req 2"), ("notice", "Notice", "Note"), ("report", "Report", "Rep")), ByName);
        Assert.Equal((0, 0, 0, 0), (again.Inserted, again.Updated, again.Adopted, again.Retired));
        Assert.Equal(4, await db.LetterTemplates.CountAsync());
        Assert.False((await db.LetterTemplates.SingleAsync(t => t.Name == "Request" && t.LetterType == "Internal")).IsActive);
        db.LetterTemplates.Remove(await db.LetterTemplates.SingleAsync(t => t.Name == "Weekly report"));
        await db.SaveChangesAsync();
        Assert.Equal(0, (await new ReferenceDataApplier(db).ApplyAsync(payload, ByName)).Inserted);
        Assert.Equal(3, await db.LetterTemplates.CountAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReferenceDataApplier(db).ApplyAsync(payload, new ReferenceListBinding<LetterTemplate>("letter-template", null)));   // neither a key nor MatchBy
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReferenceDataApplier(db).ApplyAsync(payload, new ReferenceListBinding<LetterTemplate>("letter-template", null, MatchBy: ["Priority"])));   // not a value of the list
    }

    // SCRUM-1192: a value that names another table's row by its code
    private static ReferenceListBinding<MaintenanceGroup> Groups => new("maintenance-group", nameof(MaintenanceGroup.Code), nameof(MaintenanceGroup.IsActive),
        Lookups: [new ReferenceLookup("disciplineId", typeof(Discipline), nameof(Discipline.Code), nameof(Discipline.DisciplineId))]);

    private static string GroupRows(params (string Code, string Discipline)[] rows)
        => "{ \"list\": \"maintenance-group\", \"owner\": \"platform\", \"rows\": [" + string.Join(",", rows.Select(r => $"{{ \"key\": \"{r.Code}\", \"values\": {{ \"name\": \"Group {r.Code}\", \"disciplineId\": \"{r.Discipline}\", \"isActive\": true }} }}")) + "] }";

    [Fact]
    public async Task A_value_naming_a_row_by_its_code_is_written_as_its_key_and_an_unknown_code_skips_the_row()
    {
        var db = Db();
        db.Disciplines.AddRange(new Discipline { DisciplineId = 3, Code = "MECH", Name = "Mechanical" }, new Discipline { DisciplineId = 4, Code = "ELEC", Name = "Electrical" });
        await db.SaveChangesAsync();

        var first = await new ReferenceDataApplier(db).ApplyAsync(GroupRows(("G1", "mech"), ("G2", "ELEC"), ("G3", "NOPE")), Groups);
        Assert.Equal(2, first.Inserted);
        Assert.Equal(["G3: disciplineId 'NOPE'"], first.Unresolved);                       // skipped and reported, never written with a null key
        Assert.Equal(3, (await db.MaintenanceGroups.SingleAsync(g => g.Code == "G1")).DisciplineId);   // the code, in any case, is the discipline's key
        Assert.False(await db.MaintenanceGroups.AnyAsync(g => g.Code == "G3"));

        var again = await new ReferenceDataApplier(db).ApplyAsync(GroupRows(("G1", "MECH"), ("G2", "GONE")), Groups);
        Assert.Equal((0, 0, 0), (again.Inserted, again.Updated, again.Retired));              // G2 now names a missing code: left as it is, not retired
        Assert.Equal(["G2: disciplineId 'GONE'"], again.Unresolved);
        Assert.True((await db.MaintenanceGroups.SingleAsync(g => g.Code == "G2")).IsActive);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReferenceDataApplier(db).ApplyAsync(GroupRows(("G1", "MECH")),
            Groups with { Lookups = [new ReferenceLookup("parentId", typeof(Discipline), "Code", "DisciplineId")] }));   // not a value of the list
    }

    [Fact]
    public async Task The_letter_templates_are_the_seven_of_the_old_seeder()
    {
        var db = Db();
        var first = await ReferenceDataCatalog.ApplyAsync(db, "letter-template");
        var again = await ReferenceDataCatalog.ApplyAsync(db, "letter-template");
        Assert.Equal(7, first.Inserted);
        Assert.Equal((0, 0, 0, 0), (again.Inserted, again.Updated, again.Adopted, again.Retired));
        var formal = await db.LetterTemplates.SingleAsync(t => t.Name == "Formal Notice / ابلاغیه‌ی رسمی");
        Assert.Equal(("Internal", "High", "Confidential", true), (formal.LetterType, formal.Priority, formal.ConfidentialityLevel, formal.IsActive));
        Assert.All(await db.LetterTemplates.ToListAsync(), t => Assert.Contains("{{SenderName}}", t.Body));
    }

    [Theory]
    [MemberData(nameof(Lists))]
    public void A_shipped_list_is_a_valid_definition_with_unique_rows(string list)
        => Assert.Empty(new PEMS.Application.Definitions.ReferenceDataPart().Validate(ReferenceDataCatalog.LoadPayload(list), new PEMS.Application.Definitions.DefinitionLimits()));

    [Fact]
    public async Task A_clean_install_gets_the_rows_of_the_old_seeder_and_applying_again_changes_nothing()
    {
        var db = Db();
        var first = await ReferenceDataCatalog.ApplyAsync(db, "material-uom");
        var again = await ReferenceDataCatalog.ApplyAsync(db, "material-uom");

        Assert.Equal(12, first.Inserted);
        Assert.Equal((0, 0, 0, 0), (again.Inserted, again.Updated, again.Adopted, again.Retired));
        var codes = await db.MaterialUOMs.OrderBy(x => x.Code).Select(x => x.Code).ToListAsync();
        Assert.Equal(["BAG", "BOX", "DRUM", "KG", "LT", "MT", "MTR", "NO", "PAIR", "PCS", "ROLL", "SET"], codes);
        Assert.All(await db.MaterialUOMs.ToListAsync(), x => Assert.True(x.IsActive));
        Assert.Equal(12, await db.ReferenceDataRowStates.CountAsync());
    }

    [Fact]
    public async Task The_maintenance_types_keep_their_order_and_the_system_default_mark()
    {
        var db = Db();
        await ReferenceDataCatalog.ApplyAsync(db, "maintenance-type");

        var corrective = await db.MaintenanceTypes.SingleAsync(x => x.Code == "CORRECTIVE");
        Assert.Equal(("Corrective", "اصلاحی", 10, true, true), (corrective.Name, corrective.NameFa, corrective.DisplayOrder, corrective.IsSystemDefault, corrective.IsActive));
        Assert.Equal(18, await db.MaintenanceTypes.CountAsync());
    }

    [Fact]
    public async Task The_standard_references_are_the_rows_of_the_old_seeder()   // SCRUM-1183: same codes, IsSystemDefault, Status Current, Edition only on the condition monitoring standards
    {
        var db = Db();
        var first = await ReferenceDataCatalog.ApplyAsync(db, "standard-reference");

        Assert.Equal(20, first.Inserted);
        var iso = await db.StandardReferences.SingleAsync(x => x.Code == "ISO-14224");
        Assert.Equal(("ISO", "14224", "Reliability Data", "Current", true, true, (string?)null), (iso.Organization, iso.StandardNumber, iso.Category, iso.Status, iso.IsSystemDefault, iso.IsActive, iso.Edition));
        Assert.Equal("2016", (await db.StandardReferences.SingleAsync(x => x.Code == "ISO-20816-1")).Edition);
        Assert.Equal(3, await db.StandardReferences.CountAsync(x => x.Edition != null));
        var again = await ReferenceDataCatalog.ApplyAsync(db, "standard-reference");
        Assert.Equal((0, 0, 0, 0), (again.Inserted, again.Updated, again.Adopted, again.Retired));
    }

    [Fact]
    public async Task A_row_deleted_in_its_table_comes_back_and_is_still_the_products()   // SCRUM-1397: it was remembered a second time, which the unique index of the states refuses
    {
        var db = Db();
        var applier = new ReferenceDataApplier(db);
        await applier.ApplyAsync(Uom(("KG", "Kilogram"), ("LT", "Liter")), Binding);
        db.MaterialUOMs.Remove(await db.MaterialUOMs.SingleAsync(x => x.Code == "KG"));
        await db.SaveChangesAsync();

        Assert.Equal(1, (await applier.ApplyAsync(Uom(("KG", "Kilogram"), ("LT", "Liter")), Binding)).Inserted);
        Assert.Equal(["KG", "LT"], (await db.ReferenceDataRowStates.ToListAsync()).Select(s => s.RowKey).Order(StringComparer.Ordinal));
        Assert.Equal(1, (await applier.ApplyAsync(Uom(("KG", "Kilogramme"), ("LT", "Liter")), Binding)).Updated);
    }

    [Fact]
    public async Task A_customer_edit_survives_an_update_and_is_reported_as_upstream_changed()
    {
        var db = Db();
        var applier = new ReferenceDataApplier(db);
        await applier.ApplyAsync(Uom(("KG", "Kilogram"), ("LT", "Liter")), Binding);
        (await db.MaterialUOMs.SingleAsync(x => x.Code == "KG")).Name = "Kilo (our name)";
        await db.SaveChangesAsync();

        var result = await applier.ApplyAsync(Uom(("KG", "Kilogramme"), ("LT", "Litre")), Binding);

        Assert.Equal("Kilo (our name)", (await db.MaterialUOMs.SingleAsync(x => x.Code == "KG")).Name);
        Assert.Equal("Litre", (await db.MaterialUOMs.SingleAsync(x => x.Code == "LT")).Name);   // unedited: updated by us
        Assert.Equal(1, result.Updated);
        Assert.Equal(["KG: name"], result.UpstreamChanged);
    }

    [Fact]
    public async Task A_row_the_customer_created_is_never_touched_even_with_the_same_key()
    {
        var db = Db();
        db.MaterialUOMs.Add(new MaterialUOM { Code = "KG", Name = "Our kilo", IsActive = true });
        await db.SaveChangesAsync();

        var result = await new ReferenceDataApplier(db).ApplyAsync(Uom(("KG", "Kilogram")), Binding);

        Assert.Equal("Our kilo", (await db.MaterialUOMs.SingleAsync()).Name);
        Assert.Equal((0, 0, 0), (result.Inserted, result.Updated, result.Adopted));
        Assert.Equal(["KG: name"], result.UpstreamChanged);
    }

    [Fact]
    public async Task A_row_that_already_has_the_shipped_values_is_adopted_and_then_updated_by_the_product()
    {
        var db = Db();
        db.MaterialUOMs.Add(new MaterialUOM { Code = "kg", Name = "Kilogram", IsActive = true });   // an install made by the old seeder, other case of the key
        await db.SaveChangesAsync();
        var applier = new ReferenceDataApplier(db);

        var first = await applier.ApplyAsync(Uom(("KG", "Kilogram")), Binding);
        var second = await applier.ApplyAsync(Uom(("KG", "Kilogramme")), Binding);

        Assert.Equal((0, 1), (first.Inserted, first.Adopted));
        Assert.Equal(1, second.Updated);
        Assert.Equal("Kilogramme", (await db.MaterialUOMs.SingleAsync()).Name);
    }

    [Fact]
    public async Task A_row_the_product_stops_shipping_is_retired_not_deleted_and_a_customer_row_stays()
    {
        var db = Db();
        var applier = new ReferenceDataApplier(db);
        await applier.ApplyAsync(Uom(("KG", "Kilogram"), ("LT", "Liter")), Binding);
        db.MaterialUOMs.Add(new MaterialUOM { Code = "OURS", Name = "Ours", IsActive = true });
        await db.SaveChangesAsync();

        var result = await applier.ApplyAsync(Uom(("KG", "Kilogram")), Binding);

        Assert.Equal(1, result.Retired);
        Assert.False((await db.MaterialUOMs.SingleAsync(x => x.Code == "LT")).IsActive);
        Assert.True((await db.MaterialUOMs.SingleAsync(x => x.Code == "OURS")).IsActive);
        Assert.Equal(3, await db.MaterialUOMs.CountAsync());
    }

    [Fact]
    public async Task A_list_with_an_unknown_property_is_refused()
    {
        var bad = "{ \"list\": \"material-uom\", \"owner\": \"platform\", \"rows\": [ { \"key\": \"KG\", \"values\": { \"colour\": \"red\" } } ] }";
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReferenceDataApplier(Db()).ApplyAsync(bad, Binding));
    }

    // SCRUM-1250 (N9): the lists are read from the definition store
    private static IServiceProvider App(PEMSDbContext db, params (string Key, string Payload)[] lists)
        => new ServiceCollection().AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(lists.Select(l => new PublishedDefinition("reference-data", l.Key, "core", 1, l.Payload, "hash")).ToArray())).BuildServiceProvider();

    private static string Bundle(string list) => "{ \"lists\": [ " + list.Replace("{ \"list\": \"material-uom\"", "{ \"key\": \"material-uom\", \"list\": \"material-uom\"") + " ] }";

    [Fact]
    public async Task SCRUM_1250_the_published_list_is_applied_and_the_rows_keep_their_rules()
    {
        var db = Db();
        await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("platform", Bundle(Uom(("KG", "Kilogram"), ("LT", "Liter"))))), "material-uom");
        Assert.Equal(["KG", "LT"], await db.MaterialUOMs.OrderBy(x => x.Code).Select(x => x.Code).ToListAsync());   // the stored list, not the shipped file (12 rows)

        (await db.MaterialUOMs.SingleAsync(x => x.Code == "KG")).Name = "Kilo (our name)";
        await db.SaveChangesAsync();
        var kept = await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("platform", Bundle(Uom(("KG", "Kilogramme"), ("LT", "Litre"), ("M", "Metre"))))), "material-uom");
        Assert.Contains("KG: name", Assert.Single(kept));
        Assert.Equal(["Kilo (our name)", "Litre", "Metre"], await db.MaterialUOMs.OrderBy(x => x.Code).Select(x => x.Name).ToListAsync());

        // the undo: the old text again, the added row inactive and not deleted
        await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("platform", Bundle(Uom(("KG", "Kilogram"), ("LT", "Liter"))))), "material-uom");
        Assert.Equal("Liter", (await db.MaterialUOMs.SingleAsync(x => x.Code == "LT")).Name);
        Assert.False((await db.MaterialUOMs.SingleAsync(x => x.Code == "M")).IsActive);
    }

    [Fact]
    public async Task SCRUM_1250_a_list_the_store_does_not_hold_is_the_shipped_one()
    {
        var db = Db();
        Assert.Empty(await ReferenceDataCatalog.ApplyStoredAsync(App(db), "material-uom"));
        Assert.Equal(12, await db.MaterialUOMs.CountAsync());
        var bare = Db();
        await ReferenceDataCatalog.ApplyStoredAsync(new ServiceCollection().AddSingleton(bare).BuildServiceProvider(), "material-uom");   // no store at all
        Assert.Equal(12, await bare.MaterialUOMs.CountAsync());
    }

    [Fact]
    public async Task SCRUM_1250_a_stored_list_that_cannot_be_applied_is_reported_and_changes_nothing()
    {
        var db = Db();
        await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("material-uom", Uom(("KG", "Kilogram")))), "material-uom");
        var wrong = Uom(("KG", "Kilogramme"), ("LT", "Liter")).Replace("\"name\"", "\"colour\"");
        Assert.Contains("not applied", Assert.Single(await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("material-uom", wrong)), "material-uom")));
        await db.SaveChangesAsync();
        Assert.Equal("Kilogram", (await db.MaterialUOMs.SingleAsync()).Name);
    }

    [Fact]
    public async Task SCRUM_1250_the_list_of_a_bundle_counts_over_a_list_of_the_same_key_beside_it()
    {
        var db = Db();
        await ReferenceDataCatalog.ApplyStoredAsync(App(db, ("material-uom", Uom(("KG", "Single"))), ("platform", Bundle(Uom(("KG", "Bundle"))))), "material-uom");
        Assert.Equal("Bundle", (await db.MaterialUOMs.SingleAsync()).Name);
    }
}

using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2g, generic parts): the code-list matchers as module data (<c>settings.codeMatchers</c>, one engine for the number patterns and the imports), the createWhenMissing of a
/// <c>resolve</c> entry with a seeded child row, the document-type page registry, the command-palette actions and the VDR matrix rows as definition data. Light: in-memory database only.
/// </summary>
public sealed class Wave2gGenericPartsTests
{
    private static IDefinitionStore Store() => new StubDefinitionStore(new PublishedDefinition("module", "core", "core", 1,
        new JsonObject { ["settings"] = new JsonObject { ["codeMatchers"] = ShippedDefinitions.Settings("codeMatchers") } }.ToJsonString(), "h"));

    private static async Task<CodeListMatcher> MatcherAsync()
    {
        var db = PemsDbContextFactory.CreateInMemory("w2g-matcher-" + Guid.NewGuid());
        db.Disciplines.AddRange(
            new Discipline { Code = "MECH", Name = "Mechanical", ImportAliases = "ME, MEC" },
            new Discipline { Code = "PROC", Name = "Process", ImportAliases = "PR" },
            new Discipline { Code = "ELEC", Name = "Electrical" },
            new Discipline { Code = "OLD", Name = "Retired", IsActive = false });
        db.DocumentTypeCodes.AddRange(new DocumentTypeCode { Code = "DWG", Name = "Drawing", ImportAliases = "DRW" }, new DocumentTypeCode { Code = "RPT", Name = "Report" });
        db.VendorDocumentTypologyCodes.Add(new VendorDocumentTypologyCode { Code = "A01", Description = "Datasheet for pumps" });
        await db.SaveChangesAsync();
        return new CodeListMatcher(db, Store());
    }

    [Theory]
    [InlineData("discipline", "MECH", "MECH")]            // the code, without case
    [InlineData("discipline", " mech ", "MECH")]
    [InlineData("discipline", "me", "MECH")]              // an alias comes before the near step
    [InlineData("discipline", "Process", "PROC")]         // the whole name
    [InlineData("discipline", "MECH.", "MECH")]           // near: the text starts with the code
    [InlineData("discipline", "Electrical Static", "ELEC")]   // near: the text holds the name
    [InlineData("discipline", "lectric", "ELEC")]         // near: the name holds the text
    [InlineData("discipline", "OLD", null)]               // an inactive row is never matched
    [InlineData("discipline", "zzz", null)]
    [InlineData("discipline", "", null)]
    [InlineData("document-type", "drw", "DWG")]
    [InlineData("document-type", "Report", "RPT")]
    [InlineData("typology", "a01", "A01")]
    [InlineData("typology", "datasheet", "A01")]          // contains: the description holds the text
    [InlineData("typology", "A01.x", null)]               // no near step for this list
    [InlineData("nope", "MECH", null)]
    public async Task The_shipped_matchers_find_the_row_the_old_matchers_found(string key, string raw, string? code)
        => Assert.Equal(code, (await (await MatcherAsync()).MatchAsync(key, raw))?.Code);

    [Fact]
    public async Task A_match_carries_the_key_of_the_row_and_an_unknown_matcher_is_not_defined()
    {
        var matcher = await MatcherAsync();
        Assert.True((await matcher.MatchAsync("discipline", "ELEC"))!.Id > 0);
        Assert.True(await matcher.IsDefinedAsync("typology"));
        Assert.False(await matcher.IsDefinedAsync("nope"));
    }

    [Fact]
    public async Task A_matcher_whose_entity_or_property_does_not_exist_is_not_defined_instead_of_failing()
    {
        var module = new PublishedDefinition("module", "x", "core", 1, """{ "settings": { "codeMatchers": { "a": { "entity": "Nothing", "code": "Code", "name": "Name", "steps": ["code"] }, "b": { "entity": "Discipline", "code": "Nope", "name": "Name", "steps": ["code"] }, "c": { "entity": "Discipline", "code": "Code", "name": "Name", "active": "Name", "steps": ["code"] } } } }""", "h");
        var matcher = new CodeListMatcher(PemsDbContextFactory.CreateInMemory("w2g-bad-" + Guid.NewGuid()), new StubDefinitionStore(module));
        foreach (var key in new[] { "a", "b", "c" }) Assert.False(await matcher.IsDefinedAsync(key), key);
    }

    [Fact]
    public void The_shipped_matchers_name_entities_and_properties_of_the_product()
    {
        var db = PemsDbContextFactory.CreateInMemory("w2g-shape-" + Guid.NewGuid());
        foreach (var (key, node) in ShippedDefinitions.Settings("codeMatchers"))
        {
            var spec = node!.AsObject();
            var entity = db.Model.GetEntityTypes().Single(e => e.ClrType.Name == (string)spec["entity"]!);
            foreach (var property in new[] { "code", "name", "aliases", "active" }.Select(p => (string?)spec[p]).OfType<string>())
                Assert.NotNull(entity.ClrType.GetProperty(property));
            Assert.All(spec["steps"]!.AsArray(), step => Assert.Contains((string)step!, CodeListSteps.All));
        }
    }

    private static IReadOnlyList<DefinitionFieldError> Check(string settings)
        => new ModuleDefinitionKind().Validate("{ \"enabled\": true, \"settings\": " + settings + " }", new DefinitionLimits());

    [Theory]
    [InlineData("""{ "codeMatchers": { "a-b": { "entity": "Discipline", "code": "Code", "name": "Name", "aliases": "ImportAliases", "active": "IsActive", "steps": ["code", "alias", "near"] } } }""", true)]
    [InlineData("""{ "codeMatchers": { "A": { "entity": "Discipline", "code": "Code", "name": "Name", "steps": ["code"] } } }""", false)]
    [InlineData("""{ "codeMatchers": { "a": { "entity": "Discipline", "code": "Code", "name": "Name", "steps": [] } } }""", false)]
    [InlineData("""{ "codeMatchers": { "a": { "entity": "Discipline", "code": "Code", "name": "Name", "steps": ["fuzzy"] } } }""", false)]
    [InlineData("""{ "codeMatchers": { "a": { "entity": "Discipline", "code": "Code", "name": "Name", "steps": ["alias"] } } }""", false)]
    [InlineData("""{ "codeMatchers": { "a": { "entity": "Discipline; drop", "code": "Code", "name": "Name", "steps": ["code"] } } }""", false)]
    [InlineData("""{ "codeMatchers": { "a": { "entity": "Discipline", "code": "Code", "name": "Name", "steps": ["code"], "sql": "x" } } }""", false)]
    [InlineData("""{ "documentTargets": { "VDRItem": { "address": "/VDR/Details/{id}" } } }""", true)]
    [InlineData("""{ "documentTargets": { "X": [ { "model": "vdr.item", "id": "A", "when": "B" }, { "address": "/a/{id}" } ] } }""", true)]
    [InlineData("""{ "documentTargets": { "X": { "address": "/a/{id}", "model": "vdr.item" } } }""", false)]
    [InlineData("""{ "documentTargets": { "kind:Vendor": { "address": "/VDR/Details/{id}" } } }""", true)]
    [InlineData("""{ "documentTargets": { "kind:": { "address": "/VDR/Details/{id}" } } }""", false)]
    [InlineData("""{ "documentTargets": { "X": { "address": "//evil/{id}" } } }""", false)]
    [InlineData("""{ "documentTargets": { "X": { "address": "/a" } } }""", false)]
    [InlineData("""{ "documentTargets": { "X": { "model": "vdr" } } }""", false)]
    [InlineData("""{ "paletteActions": [ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" }, "permission": "VDR.Create" } ] }""", true)]
    [InlineData("""{ "paletteActions": [ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" } } ] }""", true)]
    [InlineData("""{ "paletteActions": [ { "url": "https://x", "icon": "bi-x", "title": { "fa": "ا", "en": "A" } } ] }""", false)]
    [InlineData("""{ "paletteActions": [ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" }, "permission": "VDR" } ] }""", false)]
    public void The_new_settings_groups_are_checked(string settings, bool valid) => Assert.Equal(valid, Check(settings).Count == 0);

    [Fact]
    public void The_shipped_modules_that_hold_the_new_settings_validate()
    {
        Assert.Empty(new ModuleDefinitionKind().Validate(ShippedDefinitions.Payload("module", "core").ToJsonString(), new DefinitionLimits()));
        foreach (var module in new[] { "admin", "documents", "organization", "permits", "supply", "vdr", "warehouse", "work" }) Assert.Empty(Check(ShippedDefinitions.Payload("module", module)["settings"]!.ToJsonString()));
    }

    // ---- resolve with create (createWhenMissing) and a seeded child row that carries a posted value

    private static IReadOnlyList<DefinitionFieldError> ResolveErrors(string create)
    {
        var errors = new List<DefinitionFieldError>();
        RecordResolve.Check(JsonNode.Parse("""{ "resolve": { "vendorId": { "from": "vendorName", "field": "vendor", "by": "Name", "create": """ + create + " } } }")!.AsObject(), errors);
        return errors;
    }

    [Fact]
    public void A_resolve_entry_may_create_the_row_it_does_not_find_and_a_wrong_create_is_refused()
    {
        Assert.Empty(ResolveErrors("""{ "values": { "Name": "{text}", "RiskLevel": "Unknown", "IsActive": true, "CreatedDate": "{now}" }, "permission": "Vendors.Create" }"""));
        Assert.Empty(ResolveErrors("""{ "values": { "Name": "{text}" } }"""));
        Assert.Equal(["/resolve/vendorId/create"], ResolveErrors("""{ }""").Select(e => e.Pointer));
        Assert.Equal(["/resolve/vendorId/create"], ResolveErrors("""{ "values": { } }""").Select(e => e.Pointer));
        Assert.Equal(["/resolve/vendorId/create"], ResolveErrors("""{ "values": { "Na me": "x" } }""").Select(e => e.Pointer));
        Assert.Equal(["/resolve/vendorId/create"], ResolveErrors("""{ "values": { "Name": { "a": 1 } } }""").Select(e => e.Pointer));
        Assert.Equal(["/resolve/vendorId/create"], ResolveErrors("""{ "values": { "Name": "{text}" }, "sql": "x" }""").Select(e => e.Pointer));
        Assert.Equal(["/resolve/vendorId/create/permission"], ResolveErrors("""{ "values": { "Name": "{text}" }, "permission": "Vendors" }""").Select(e => e.Pointer));
    }

    [Fact]
    public void A_seed_value_may_be_a_posted_value_and_a_bad_name_is_refused()
    {
        string[] Pointers(string value)
        {
            var errors = new List<DefinitionFieldError>();
            RecordSeeds.Check(JsonNode.Parse("""{ "seed": [ { "recordType": "x.child", "parent": "item", "values": { "file": """ + value + " } } ] }")!.AsObject(), errors);
            return errors.Select(e => e.Pointer).ToArray();
        }
        Assert.Empty(Pointers("\"field:attachmentId\""));
        Assert.Equal(["/seed/0/values/file"], Pointers("\"field:\""));
        Assert.Equal(["/seed/0/values/file"], Pointers("\"field:a b\""));
    }

    [Fact]
    public void The_shipped_intake_action_uses_both_and_the_item_model_validates()
    {
        var action = ShippedDefinitions.Payload("action", "vdr-intake-create")["parameters"]!["steps"]![0]!["parameters"]!.AsObject();
        var errors = new List<DefinitionFieldError>();
        RecordResolve.Check(action, errors);
        RecordSeeds.Check(action, errors);
        Assert.Empty(errors);
        Assert.Null(action["resolve"]!["vendorId"]!["create"]!["permission"]);   // the intake made a missing vendor without a right of its own, as the service it replaces did
        // found on a running main: the table is adopted without an entity, so nothing gives the not-null columns their initial value; the action states them (the item was refused with a null SequenceNo)
        Assert.Equal(0, (int?)action["defaults"]!["sequence-no"]);
        Assert.False((bool?)action["defaults"]!["multi-discipline"]);
        Assert.Equal("vdr.submission", (string?)action["seed"]![0]!["recordType"]);
        Assert.Equal("field:attachmentId", (string?)action["seed"]![0]!["values"]!["main-file"]);
    }

    // ---- the VDR matrix rows left PermissionService

    [Fact]
    public async Task The_shipped_vdr_defaults_give_the_five_roles_their_rows_and_never_overwrite_one()
    {
        var db = PemsDbContextFactory.CreateInMemory("w2g-vdr-matrix-" + Guid.NewGuid());
        db.RolePermissions.Add(new RolePermission { RoleName = "DocumentController", ModuleName = "VDR", CanView = true });   // an administrator narrowed this one
        await db.SaveChangesAsync();

        await ShippedPermissionSets.ApplyAsync(db, "vdr-defaults");

        var rows = await db.RolePermissions.Where(r => r.ModuleName == "VDR").ToListAsync();
        Assert.Equal(5, rows.Count);
        Assert.False(rows.Single(r => r.RoleName == "DocumentController").CanCreate);   // kept as it was
        var manager = rows.Single(r => r.RoleName == "EngineeringManager");
        Assert.True(manager.CanView && manager.CanCreate && manager.CanEdit && manager.CanDelete && manager.CanApprove && manager.CanHold && manager.CanReleaseHold && !manager.CanFreeze);
        var supervisor = rows.Single(r => r.RoleName == "EngineeringSupervisor");
        Assert.True(supervisor.CanHold && supervisor.CanReleaseHold && !supervisor.CanCreate && !supervisor.CanEdit);
        var engineer = rows.Single(r => r.RoleName == "DisciplineEngineer");
        Assert.True(engineer.CanEdit && engineer.CanApprove && engineer.CanHold && !engineer.CanReleaseHold && !engineer.CanCreate);
        var viewer = rows.Single(r => r.RoleName == "Viewer");
        Assert.True(viewer.CanView && !viewer.CanCreate && !viewer.CanEdit && !viewer.CanHold);

        await ShippedPermissionSets.ApplyAsync(db, "vdr-defaults");   // a second run adds nothing
        Assert.Equal(5, await db.RolePermissions.CountAsync(r => r.ModuleName == "VDR"));
    }

    [Fact]
    public async Task The_permission_service_no_longer_seeds_vdr_rows()
    {
        var db = PemsDbContextFactory.CreateInMemory("w2g-vdr-service-" + Guid.NewGuid());
        await PEMS.Tests.TestSupport.ShippedPermissionSets.ApplyDefaultsAsync(db);
        Assert.Equal(0, await db.RolePermissions.CountAsync(r => r.ModuleName == "VDR"));
    }

    // ---- the palette action

    [Fact]
    public void The_new_vdr_palette_action_is_model_data_with_the_permission_of_its_page()
    {
        var action = ShippedDefinitions.Payload("model", "vdr.item")["palette"]![0]!;   // SCRUM-1250 (wave 3, E6): the palette of a model, no longer the module's settings
        Assert.Equal("VDR.Create", (string?)action["permission"]);
        Assert.Equal("/f/vdr-create", (string?)action["url"]);
        Assert.DoesNotContain("NewVdr", File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Navigation", "CommandPaletteService.cs")), StringComparison.Ordinal);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}

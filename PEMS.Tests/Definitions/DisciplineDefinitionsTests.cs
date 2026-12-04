using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-682: the Discipline master-data page and the workspace list are definitions over service operations; the permissions of the old controller are kept by the operations and the catalog, and every shipped definition names a registered operation.</summary>
public sealed class DisciplineDefinitionsTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);

    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName, kind, "core", key + ".json")))!["payload"]!;

    [Theory]
    [InlineData("DisciplineMaster", "List", "DisciplineMaster.View")]
    [InlineData("DisciplineWorkspace", "Workspaces", "DisciplineWorkspace.View")]
    [InlineData("DisciplineWorkspace", "Summary", "DisciplineWorkspace.View")]
    public void The_operations_keep_the_permission_the_controller_checked(string model, string action, string permission)
        => Assert.Equal(permission, Operations.Get(model, action)?.Permission);

    [Fact]
    public void The_catalog_loads_the_edit_form_with_the_same_master_data_permissions()
    {
        var discipline = EntityCatalog.Default().Get("Discipline")!;
        Assert.Equal(("DisciplineMaster.View", "DisciplineMaster.Create", "DisciplineMaster.Edit"), (discipline.ReadPermission, discipline.CreatePermission, discipline.EditPermission));
    }

    // ---- SCRUM-1093 (Robust DEC B5): the writes are entity actions; the rules of DisciplineMasterService.NormalizeAsync are data (transform, deny, unique)

    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Theory]
    [InlineData("disciplines-create", "entity.create")]
    [InlineData("disciplines-edit", "entity.update")]
    [InlineData("disciplines-activate", "entity.update")]
    [InlineData("disciplines-deactivate", "entity.update")]
    public void The_shipped_writes_are_entity_actions_with_valid_parameters(string key, string handler)
    {
        var payload = Shipped("action", key);
        Assert.Equal(handler, (string?)payload["handler"]);
        var parameters = payload["parameters"]!.AsObject();
        Assert.Equal("Discipline", (string?)parameters["entity"]);
        EntityWriteAction action = handler == "entity.create" ? new EntityCreateAction(null!, EntityCatalog.Default()) : new EntityUpdateAction(null!, EntityCatalog.Default());
        Assert.Empty(action.ValidateParameters(parameters));
    }

    [Fact]
    public async Task The_shipped_writes_keep_the_rules_of_the_discipline_service()
    {
        var db = "disc-" + Guid.NewGuid();
        var scopes = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new AllowAll()).BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();
        var create = new EntityCreateAction(scopes, EntityCatalog.Default());
        var update = new EntityUpdateAction(scopes, EntityCatalog.Default());
        ActionInvocation Act(string key, params (string, string?)[] values)
            => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["Admin"], "x", Shipped("action", key)["parameters"]!.AsObject());
        ActionInvocation New(string code, string name, string? aliases = null, string? transmittal = null)
            => Act("disciplines-create", ("code", code), ("name", name), ("description", null), ("importAliases", aliases), ("transmittalCode", transmittal));
        static string? Refusal(ActionOutcome o) => (o.FormError ?? o.FieldErrors?.Values.FirstOrDefault())?.Resolve(new CultureInfo("en"));
        const string codeTaken = "Another discipline already uses this code.", aliasTaken = "An import alias clashes with another discipline code, name or alias.",
            oneLetter = "Transmittal code must be a single letter.";

        // the code and the transmittal code in capitals, the aliases trimmed and each once (case ignored), active, with a creation date
        Assert.True((await create.ExecuteAsync(New(" mec ", "Mechanical Eng", "ME, Mech, me,", "m"), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var mec = await ctx.Disciplines.SingleAsync();
            Assert.Equal(("MEC", "Mechanical Eng", "ME, Mech", "M", true), (mec.Code, mec.Name, mec.ImportAliases, mec.TransmittalCode, mec.IsActive));
            Assert.NotEqual(default, mec.CreatedDate);
        }
        Assert.Equal(codeTaken, Refusal(await create.ExecuteAsync(New("mec", "Other name"), CancellationToken.None)));
        Assert.Equal("Another discipline already uses this name.", Refusal(await create.ExecuteAsync(New("NEW", "mechanical eng"), CancellationToken.None)));
        Assert.Equal(aliasTaken, Refusal(await create.ExecuteAsync(New("ELE", "Electrical", "me"), CancellationToken.None)));               // another discipline's alias
        Assert.Equal(aliasTaken, Refusal(await create.ExecuteAsync(New("ELE", "Electrical", "x, MEC"), CancellationToken.None)));           // another discipline's code
        Assert.Equal(aliasTaken, Refusal(await create.ExecuteAsync(New("ELE", "Electrical", "mechanical eng"), CancellationToken.None)));   // another discipline's name
        Assert.Contains("code", (await create.ExecuteAsync(New(" ", "x"), CancellationToken.None)).FieldErrors!.Keys);
        Assert.Equal(oneLetter, Refusal(await create.ExecuteAsync(New("TTT", "Tx", null, "12"), CancellationToken.None)));
        Assert.Equal(oneLetter, Refusal(await create.ExecuteAsync(New("TTT", "Tx", null, "1"), CancellationToken.None)));
        Assert.Equal("Code or name is too long.", Refusal(await create.ExecuteAsync(New(new string('C', 21), "Long"), CancellationToken.None)));
        Assert.True((await create.ExecuteAsync(New("ELE", "Electrical", "EL, Mechan", "e"), CancellationToken.None)).Ok);   // "Mechan" is only a part of another name
        string id;
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) id = (await ctx.Disciplines.SingleAsync(d => d.Code == "ELE")).DisciplineId.ToString(CultureInfo.InvariantCulture);

        ActionInvocation Edit(string code, string name, string? aliases, string? transmittal)
            => Act("disciplines-edit", ("id", id), ("code", code), ("name", name), ("description", "d2"), ("importAliases", aliases), ("transmittalCode", transmittal));
        Assert.Equal(codeTaken, Refusal(await update.ExecuteAsync(Edit("MEC", "Electrical", null, null), CancellationToken.None)));   // an edit cannot take another code
        Assert.True((await update.ExecuteAsync(Edit("ele", "Electrical Systems", "EL, Elec, el", "E"), CancellationToken.None)).Ok);   // its own code and aliases are fine
        Assert.True((await update.ExecuteAsync(Act("disciplines-deactivate", ("id", id)), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) Assert.False((await ctx.Disciplines.SingleAsync(d => d.Code == "ELE")).IsActive);
        Assert.True((await update.ExecuteAsync(Act("disciplines-deactivate", ("id", id)), CancellationToken.None)).Ok);   // already inactive: done, as SetActive was
        Assert.True((await update.ExecuteAsync(Act("disciplines-activate", ("id", id)), CancellationToken.None)).Ok);
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            var ele = await ctx.Disciplines.SingleAsync(d => d.Code == "ELE");
            Assert.Equal(("Electrical Systems", "d2", "EL, Elec", "E", true), (ele.Name, ele.Description, ele.ImportAliases, ele.TransmittalCode, ele.IsActive));
            Assert.Equal(2, await ctx.Disciplines.CountAsync());
        }
        Assert.False((await update.ExecuteAsync(Act("disciplines-activate", ("id", "9999")), CancellationToken.None)).Ok);
    }

    [Fact]
    public void The_grids_read_through_registered_operations()
    {
        foreach (var (key, model, action) in new[] { ("disciplines-grid", "DisciplineMaster", "List"), ("discipline-workspaces-grid", "DisciplineWorkspace", "Workspaces") })
        {
            var parameters = Shipped("data-source", key)["parameters"]!.AsObject();
            Assert.Equal((model, action), ((string?)parameters["model"], (string?)parameters["action"]));
            Assert.NotNull(Operations.Get(model, action));
        }
    }
}

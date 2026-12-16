using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-682: the Discipline master-data page and the workspace list are definitions over service operations; the permissions of the old controller are kept by the operations and the catalog, and every shipped definition names a registered operation.</summary>
public sealed class DisciplineDefinitionsTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);

    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key)!["payload"]!;

    /// <summary>SCRUM-1320: the workspace reads moved to named queries of the module documents and keep the permission the controller checked.</summary>
    [Fact]
    public void The_named_queries_keep_the_permission_the_controller_checked()
    {
        Assert.Equal("DisciplineWorkspace.View", new PEMS.Web.Functions.Documents.DisciplineWorkspacesQuery().Permission(new Dictionary<string, object?>()));
        Assert.Equal("DisciplineWorkspace.View", new PEMS.Web.Functions.Documents.DisciplineWorkspaceSummaryQuery().Permission(new Dictionary<string, object?>()));
        Assert.Equal("DisciplineWorkspace.View", new PEMS.Web.Functions.Documents.DisciplineWorkspaceVdrItemsQuery().Permission(new Dictionary<string, object?>()));
    }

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

    // ---- SCRUM-1105 (Robust DEC B5): the workspace tasks are entity definitions over DisciplineTask, with the permissions of the DisciplineWorkspace task operations

    [Fact]
    public void The_catalog_reads_and_writes_the_workspace_tasks_with_the_workspace_permissions()
    {
        var task = EntityCatalog.Default().Get("DisciplineTask")!;
        Assert.Equal(("DisciplineWorkspace.View", "DisciplineWorkspace.Create", "DisciplineWorkspace.Edit"), (task.ReadPermission, task.CreatePermission, task.EditPermission));
    }

    [Theory]
    [InlineData("discipline-task-add", "entity.create")]
    [InlineData("discipline-task-open", "entity.update")]
    [InlineData("discipline-task-in-progress", "entity.update")]
    [InlineData("discipline-task-completed", "entity.update")]
    public void The_task_writes_are_entity_actions_with_valid_parameters(string key, string handler)
    {
        var payload = Shipped("action", key);
        Assert.Equal(handler, (string?)payload["handler"]);
        var parameters = payload["parameters"]!.AsObject();
        Assert.Equal("DisciplineTask", (string?)parameters["entity"]);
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
    public void The_workspace_grid_reads_through_a_registered_operation()
    {
        var parameters = Shipped("data-source", "discipline-workspaces-grid")["parameters"]!.AsObject();
        Assert.Equal("documents.discipline-workspaces", (string?)parameters["query"]);   // SCRUM-1320: the named query of the module documents
        Assert.Equal("computed", (string?)Shipped("data-source", "discipline-workspaces-grid")["provider"]);
    }

    private sealed class Only(string permission) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? asked, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(asked is null || asked == permission);
    }

    // SCRUM-1093 (B5): the grid is the entity grid; a DisciplineMaster.View reader without the employee or document rights still gets the counts the List operation gave
    [Fact]
    public async Task The_grid_counts_every_employee_and_document_of_a_discipline_for_a_discipline_master_reader()
    {
        var payload = Shipped("data-source", "disciplines-grid");
        Assert.Equal("entity", (string?)payload["provider"]);
        var p = payload["parameters"]!.AsObject();
        Assert.Empty(new EntityGridProvider(null!, EntityCatalog.Default()).ValidateParameters(p));

        var db = "disc-" + Guid.NewGuid();
        var scopes = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Only("DisciplineMaster.View")).BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();
        using (var ctx = PemsDbContextFactory.CreateInMemory(db))
        {
            ctx.Disciplines.AddRange(new Discipline { DisciplineId = 1, Code = "MEC", Name = "Mechanical", IsActive = true }, new Discipline { DisciplineId = 2, Code = "OLD", Name = "Archive", IsActive = false },
                new Discipline { DisciplineId = 3, Code = "ELE", Name = "Electrical", IsActive = true });
            ctx.Employees.AddRange(new Employee { EmployeeId = 11, FirstName = "Ana", LastName = "A", DepartmentId = 5, DisciplineId = 1, IsActive = true },
                new Employee { EmployeeId = 12, FirstName = "Ben", LastName = "B", DepartmentId = 5, DisciplineId = 1, IsActive = false },
                new Employee { EmployeeId = 13, FirstName = "Cy", LastName = "C", DepartmentId = 5, DisciplineId = 2, IsActive = true });
            ctx.Set<EngineeringDocument>().AddRange(new EngineeringDocument { DocumentNo = "D-1", Title = "One", ProjectId = 1, DocumentType = "PFD", DisciplineId = 1 },
                new EngineeringDocument { DocumentNo = "D-2", Title = "Two", ProjectId = 1, DocumentType = "PFD", DisciplineId = 1, IsActive = false },
                new EngineeringDocument { DocumentNo = "D-3", Title = "Three", ProjectId = 1, DocumentType = "PFD" });
            await ctx.SaveChangesAsync();
        }
        var request = new GridDataRequest(GridRequest.FromQuery([]), "en", ["Viewer"], "x",
            p.ToDictionary(x => x.Key, x => (string?)(x.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : x.Value!.ToJsonString())));
        var rows = (await new EntityGridProvider(scopes, EntityCatalog.Default()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
        // active first, then by name; inactive employees and documents count, as before
        Assert.Equal(["ELE 0 0", "MEC 2 2", "OLD 1 0"], rows.Select(r => $"{r["code"]} {r["employeeCount"]} {r["documentCount"]}"));
    }
}

using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1252 (design §3.4c): the admin module is shipped as definitions and its tables [admin].[...] come from the same schema applier as every module.</summary>
public sealed class AdminModuleTests
{
    private static readonly string[] Expected = ["change-set", "definition-grant", "definition-reference", "definition-version", "model", "module", "schema-ledger", "screen", "workflow", "workflow-candidate", "workflow-history", "workflow-task", "workflow-vote"];   // SCRUM-1264: the workflow history (SCRUM-1313: ordinal key order, the models come from their containers); SCRUM-1304: the tasks and their candidates; B11: the votes

    private static Dictionary<string, ModelTable> Tables() => AdminModule.ShippedModels().Select(ModelTable.From).OfType<ModelTable>().ToDictionary(t => t.Slug, StringComparer.Ordinal);

    [Fact]
    public void The_admin_module_ships_its_models_and_each_is_valid()
    {
        var shipped = AdminModule.ShippedModels();
        Assert.Equal(Expected.Select(s => "admin." + s).ToList(), shipped.Select(d => d.Key).ToList());
        foreach (var d in shipped) Assert.Empty(new ModelDefinitionKind().Validate(d.PayloadJson, new DefinitionLimits()));
    }

    [Fact]
    public void Every_admin_table_is_admin_dot_slug_made_by_the_general_applier()
    {
        foreach (var (slug, table) in Tables())
        {
            Assert.Equal("admin", table.Module);
            var (changes, problems) = ModelSchemaPlanner.Plan(table, null);
            Assert.Empty(problems);
            Assert.StartsWith($"CREATE TABLE [admin].[{slug}] ([id] int IDENTITY", changes[0].Sql, StringComparison.Ordinal);
            Assert.All(changes.Skip(1), c => Assert.Equal("add-index", c.Change));
        }
    }

    [Theory]
    [InlineData("module", "order,is-enabled,license")]
    [InlineData("model", "workflow")]
    [InlineData("screen", "model,purpose")]
    [InlineData("workflow", "model")]
    public void The_four_definition_tables_have_the_common_columns_and_their_own(string slug, string own)
    {
        var fields = Tables()[slug].Fields.Select(f => f.Slug).ToHashSet(StringComparer.Ordinal);
        foreach (var column in new[] { "slug", "module", "title", "origin", "is-customized", "payload", "version" }.Concat(own.Split(',')))
            Assert.Contains(column, fields);
    }

    [Theory]
    [InlineData("module", "slug")]
    [InlineData("model", "module,slug")]
    [InlineData("screen", "module,model,slug")]
    [InlineData("workflow", "module,model")]
    public void The_unique_keys_follow_the_slug_scopes(string slug, string unique)
        => Assert.Contains(Tables()[slug].Indexes, i => i.Unique && string.Join(",", i.Fields) == unique);

    [Fact]
    public void The_ledger_insert_names_the_columns_of_the_schema_ledger_model()
    {
        var fields = Tables()["schema-ledger"].Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        var insert = Regex.Match(ModelSql.Ledger, @"INSERT INTO \[admin\]\.\[schema-ledger\] \(([^)]*)\)").Groups[1].Value;
        var columns = insert.Split(',').Select(c => c.Trim().Trim('[', ']')).ToList();
        Assert.Equal(10, columns.Count);   // SCRUM-1257: the change set too
        Assert.All(columns, c => Assert.Contains(c, fields));
    }

    [Fact]
    public void The_workflow_history_insert_and_select_name_the_columns_of_the_workflow_history_model()
    {
        var fields = Tables()["workflow-history"].Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        var insert = Regex.Match(ModelFlows.HistoryInsert, @"INSERT INTO \[admin\]\.\[workflow-history\] \(([^)]*)\)").Groups[1].Value;
        var columns = insert.Split(',').Select(c => c.Trim().Trim('[', ']')).ToList();
        Assert.Equal(11, columns.Count);   // SCRUM-1287: the actor's employee too; SCRUM-1399: and the act
        Assert.All(columns, c => Assert.Contains(c, fields));
        foreach (Match m in Regex.Matches(ModelFlows.HistorySelect, @"\[([a-z-]+)\]"))
            if (m.Groups[1].Value != "admin") Assert.Contains(m.Groups[1].Value, fields.Append("workflow-history"));
    }

    [Fact]
    public void The_workflow_task_and_candidate_sql_name_the_columns_of_their_models()
    {
        // SCRUM-1304 (E1-B2): one task per entry into a status, and the candidate snapshot of a responsible status
        foreach (var (table, sql) in new[]
                 {
                     ("workflow-task", ModelFlowActors.TaskInsert), ("workflow-task", ModelFlowActors.TaskClose), ("workflow-task", ModelFlowActors.OpenTaskSelect),
                     ("workflow-candidate", ModelFlowActors.CandidateInsert), ("workflow-candidate", ModelFlowActors.CandidateSelect),
                     ("workflow-vote", ModelFlowActors.VoteInsert), ("workflow-vote", ModelFlowActors.VoteCast),   // SCRUM-1304 (E1-B11)
                 })
        {
            var fields = Tables()[table].Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).Append(table).Append("admin").ToHashSet(StringComparer.Ordinal);
            var named = Regex.Matches(sql, @"\[([a-z-]+)\]").Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(named);
            Assert.All(named, c => Assert.Contains(c, fields));
        }
        Assert.Equal(["module", "model", "record", "status", "entered-at", "state", "details", "closed-at"], Tables()["workflow-task"].Fields.Select(f => f.Slug).ToArray());
        Assert.Equal(["task", "employee", "selected", "reason"], Tables()["workflow-candidate"].Fields.Select(f => f.Slug).ToArray());
    }
}

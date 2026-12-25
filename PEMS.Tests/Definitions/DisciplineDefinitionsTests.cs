using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-682: the rights of the old discipline controller stay on the discipline and the workspace task tables.</summary>
public sealed class DisciplineDefinitionsTests
{
    [Fact]
    public void The_catalog_loads_the_edit_form_with_the_same_master_data_permissions()
    {
        var discipline = EntityCatalog.Default().Get("Discipline")!;
        Assert.Equal(("DisciplineMaster.View", "DisciplineMaster.Create", "DisciplineMaster.Edit"), (discipline.ReadPermission, discipline.CreatePermission, discipline.EditPermission));
    }

    [Fact]
    public void The_catalog_reads_and_writes_the_workspace_tasks_with_the_workspace_permissions()
    {
        var task = EntityCatalog.Default().Get("DisciplineTask")!;
        Assert.Equal(("DisciplineWorkspace.View", "DisciplineWorkspace.Create", "DisciplineWorkspace.Edit"), (task.ReadPermission, task.CreatePermission, task.EditPermission));
    }
}

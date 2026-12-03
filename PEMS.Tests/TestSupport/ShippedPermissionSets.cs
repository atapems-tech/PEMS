using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1110: applies the shipped permission-set definitions to a test database the way the start does (PermissionSetApplier over the system package), in place of the removed C# permission seeders.</summary>
public static class ShippedPermissionSets
{
    public static async Task ApplyAsync(PEMSDbContext db)
    {
        IDefinitionKind[] kinds = [new PermissionSetKind()];
        using var store = new FileDefinitionStore(kinds, new DefinitionLimits(),
            new DefinitionFileOptions { Folder = Path.Combine(AppContext.BaseDirectory, "definitions-system"), Watch = false, FailOnInvalid = false },
            FilesOwnership.For(kinds));
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
        await PermissionSetApplier.ApplyAsync(services);
    }
}

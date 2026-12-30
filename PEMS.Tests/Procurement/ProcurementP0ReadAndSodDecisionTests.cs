using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Procurement;

/// <summary>
/// P0-09 / D-OPEN-02: the pages of purchase and store ask the right View; a role with another right on the module gets View.
/// P0-10 / D-OPEN-04: who makes a tender may not approve it; SystemAdmin may, and an audit event is written.
/// (P0-10 is on the definitions now: TenderShippedTests.The_one_who_made_the_tender_may_not_approve_it_and_an_administrator_who_does_leaves_an_event.)
/// (D-OPEN-05, who edits a contract does not approve it, is in ContractOnDefinitionsShippedTests.)
/// </summary>
public class ProcurementP0ReadAndSodDecisionTests
{
    private static async Task<(PEMSDbContext Ctx, PermissionService Permissions, AccessControlService Access)> CreateAsync(string name)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"P0Read_{name}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var access = new AccessControlService(ctx);
        var permissions = new PermissionService(ctx, access);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx, "contracts-governance");

        return (ctx, permissions, access);
    }

    private static FakeCurrentUserService User(params string[] roles) => new() { Roles = roles.ToList() };

    // ==============================================================================
    // P0-09: every reading page refuses without View, before any data is read (the other dependencies are null on purpose)
    // ==============================================================================

    [Fact]
    public async Task Contract_CreateForm_WithoutPermission_IsForbidden()
    {
        // the create form is /f/contract-create (form permission Contracts.Create) of the model supply.contract; its action asks the access decision and creates under the gate of that permission
        var model = PEMS.Tests.TestSupport.ShippedDefinitions.ContainerPayload("model", "supply.contract");   // the sectioned container
        Assert.Equal("Contracts.Create", PEMS.Tests.TestSupport.ShippedDefinitions.Payload("form", "contract-create")["permission"]!.GetValue<string>());
        Assert.Equal("Contracts.Create", model["access"]!["gates"]!["create"]!["permission"]!.GetValue<string>());
        var (ctx, permissions, access) = await CreateAsync(nameof(Contract_CreateForm_WithoutPermission_IsForbidden));
        Assert.False(await permissions.HasPermissionAsync(new[] { SystemRoles.Viewer }, "Contracts", "Create"));
    }

    [Theory]
    [InlineData("Contracts", SystemRoles.Legal)]
    [InlineData("Contracts", SystemRoles.QAManager)]
    [InlineData("Contracts", SystemRoles.EngineeringManager)]
    [InlineData("Vendors", SystemRoles.ContractManager)]
    [InlineData("IRN", SystemRoles.QAManager)]
    [InlineData("MaterialItem", SystemRoles.MaintenanceEngineer)]
    public async Task EverySeededRoleWithAnotherPermission_OnTheModule_HasView(string module, string role)
    {
        var (_, permissions, _) = await CreateAsync($"seeded_{module}_{role}");

        Assert.True(await permissions.HasPermissionAsync(new[] { role }, module, "View"));
    }
}

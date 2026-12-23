using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: the step <c>person.read</c>: where a named employee stands in the organization, for the rules of the steps after it. In memory.</summary>
public sealed class PersonReadStepTests
{
    private static async Task<IReadOnlyDictionary<string, string?>> ReadAsync(PEMSDbContext db, string? employee)
    {
        var scopes = new ServiceCollection().AddSingleton(db).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var outcome = await new PersonReadStep(scopes).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["employee"] = employee }, "en", [], "ana", null), CancellationToken.None);
        Assert.True(outcome.Ok);
        return outcome.Returned!;
    }

    [Fact]
    public async Task It_gives_the_discipline_and_the_domain_of_the_nearest_department_that_has_one()
    {
        using var db = PemsDbContextFactory.CreateInMemory("person-read-" + Guid.NewGuid());
        var works = new Department { Name = "Works", Code = "WRK", OrganizationDomain = "Desk" };
        db.Departments.Add(works);
        var trade = new Discipline { Name = "Trade", Code = "TRD", IsActive = true };
        db.Disciplines.Add(trade);
        await db.SaveChangesAsync();
        var shop = new Department { Name = "Shop", Code = "SHP", ParentDepartmentId = works.DepartmentId };
        db.Departments.Add(shop);
        await db.SaveChangesAsync();
        var person = new Employee { FirstName = "A", LastName = "B", DepartmentId = shop.DepartmentId, DisciplineId = trade.DisciplineId, IsActive = true };
        db.Employees.Add(person);
        await db.SaveChangesAsync();

        var read = await ReadAsync(db, person.EmployeeId.ToString());
        Assert.Equal((person.EmployeeId.ToString(), trade.DisciplineId.ToString(), "Desk"), (read["employee"], read["discipline"], read["domain"]));
        foreach (var nobody in new[] { null, "", "x", "999999" })
            Assert.All((await ReadAsync(db, nobody)).Values, Assert.Null);
    }

    [Fact]
    public void It_takes_no_parameters_and_names_what_it_returns()
    {
        var step = new PersonReadStep(null!);
        Assert.Empty(step.ValidateParameters(null));
        Assert.Equal(["/entity"], step.ValidateParameters(JsonNode.Parse("""{ "entity": "x" }""")!.AsObject()).Select(e => e.Pointer));
        Assert.Equal(["employee", "discipline", "domain"], step.ReturnedKeys(null)!);
    }
}

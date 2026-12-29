using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: <c>numberingScheme</c> next to <c>numbering</c>: the administrator's active scheme numbers a work order, else the pattern of the SHIPPED model does.</summary>
public sealed class WorkOrderNumberSchemeTests
{
    private static RecordModel Type() => ModelRecords.Parse("work", "work-order", ShippedDefinitions.Payload("model", "work.work-order"));

    private sealed class Numbers(string answer) : INumberingService
    {
        public List<string> Asked { get; } = [];
        public Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null)
        {
            Asked.Add(documentType);
            return Task.FromResult(answer);
        }
    }

    [Theory]
    [InlineData("MNT-26-007", "MNT-26-007")]   // an active scheme gives the number: the pattern has nothing left to number
    [InlineData("", null)]                      // no active scheme: the field stays empty for the pattern
    public async Task The_active_scheme_of_work_orders_goes_first(string answer, string? expected)
    {
        var numbers = new Numbers(answer);
        using var services = new ServiceCollection().AddSingleton<INumberingService>(numbers).BuildServiceProvider();
        var row = new Dictionary<string, object?> { ["work-order-number"] = null };

        Assert.Null(await RecordNumberScheme.ApplyAsync(services, Type(), row, (_, _) => Task.FromResult(false)));

        Assert.Equal(expected, row["work-order-number"]);
        Assert.Equal(["WorkOrder"], numbers.Asked);
    }

    [Theory]
    [InlineData("work-request", "request-number", "WorkRequest")]
    [InlineData("job-plan", "job-plan-number", "JobPlan")]
    public async Task A_work_request_and_a_job_plan_ask_their_scheme_too(string model, string number, string documentType)
    {
        var type = ModelRecords.Parse("work", model, ShippedDefinitions.Payload("model", "work." + model));
        var numbers = new Numbers("ADM-1");
        using var services = new ServiceCollection().AddSingleton<INumberingService>(numbers).BuildServiceProvider();
        var row = new Dictionary<string, object?> { [number] = null };

        Assert.Null(await RecordNumberScheme.ApplyAsync(services, type, row, (_, _) => Task.FromResult(false)));

        Assert.Equal("ADM-1", row[number]);
        Assert.Equal([documentType], numbers.Asked);
        Assert.NotNull(type.Field(number)!.Numbering);
    }

    [Fact]
    public async Task A_number_of_the_scheme_that_a_record_has_is_skipped_and_a_typed_one_is_not_looked_for()
    {
        var next = 0;
        var taken = new List<string>();
        Task<bool> Taken(string number) { taken.Add(number); return Task.FromResult(number is "N-1" or "N-2"); }
        Assert.Equal("N-3", await RecordNumbers.NextFreeAsync(() => Task.FromResult($"N-{++next}"), Taken));
        Assert.Equal(["N-1", "N-2", "N-3"], taken);
        Assert.Null(await RecordNumbers.NextFreeAsync(() => Task.FromResult(""), Taken));

        using var services = new ServiceCollection().AddSingleton<INumberingService>(new Numbers("MINE")).BuildServiceProvider();
        var row = new Dictionary<string, object?> { ["work-order-number"] = "MINE" };
        await RecordNumberScheme.ApplyAsync(services, Type(), row, (_, _) => Task.FromResult(true));
        Assert.Equal("MINE", row["work-order-number"]);   // the unique rule answers for a typed number
    }

    [Fact]
    public void The_field_keeps_its_pattern_and_the_scheme_step_runs_before_it()
    {
        var field = Type().Field("work-order-number")!;
        Assert.Equal(new NumberScheme("WorkOrder", null, null), field.Scheme);
        Assert.Equal("WO-{yyyy}-{counter:WorkOrder:{yyyy}:4}", field.Numbering);
        var steps = RecordWrites.CreateSteps(Type(), hasFlow: true).ToList();
        Assert.InRange(steps.IndexOf(RecordWrites.Scheme), 0, steps.IndexOf(RecordWrites.Numbering) - 1);

        var fields = JsonNode.Parse("""[ { "slug": "order-no", "type": "text", "numbering": "O-{counter:Order:GLOBAL:4}", "numberingScheme": { "type": "Order" } } ]""")!.AsArray();
        var errors = new List<DefinitionFieldError>();
        RecordNumberScheme.Validate(fields[0]!.AsObject(), "text", "/fields/0", fields, errors);
        Assert.Empty(errors);
    }
}

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1350: where the records of a test stand in their shipped flows, in place of the SQL tables [admin].[workflow-task] and [admin].[workflow-history]: the current step of a record (several steps may
/// share one stored status), whether it started in the flow, who started it and which steps each employee has taken. <see cref="InMemoryRecordSteps"/> writes it when a test registers one, and the phase access
/// reads the position from it. A record that is not in the book never started: a record of the old lifecycle.
/// </summary>
public sealed class InMemoryFlowBook : IRecordFlowPosition
{
    /// <summary>One row of the history; <see cref="Step"/> is null for the start.</summary>
    public sealed record Entry(string Model, int Record, string? Step, string? From, string To, int? Employee, string? Comment);

    private static readonly ConcurrentDictionary<string, ModelFlow> Flows = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<PEMSDbContext, InMemoryFlowBook> Books = new();
    private readonly List<Entry> _entries = [];
    private readonly Dictionary<(string Model, int Record), List<VoteSlot>> _votes = [];

    /// <summary>SCRUM-1399: the book of the flows beside the records of a test database, by the address of the flow.</summary>
    public static InMemoryFlowBook For(PEMSDbContext db) => Books.GetValue(db, _ => new InMemoryFlowBook());

    /// <summary>The shipped flow of a model.</summary>
    public static ModelFlow Flow(string model)
        => Flows.GetOrAdd(model, key => ModelFlow.Parse(key, ShippedDefinitions.Payload("workflow", key).ToJsonString()) ?? throw new InvalidOperationException($"No flow {key}."));

    public IReadOnlyList<Entry> Of(string model, int record) => _entries.Where(e => e.Model == model && e.Record == record).ToList();
    public string? Status(string model, int record) => Of(model, record).LastOrDefault()?.To;
    public bool Started(string model, int record) => Of(model, record).Any(e => e.Step is null);
    public int? Initiator(string model, int record) => Of(model, record).LastOrDefault(e => e.Step is null)?.Employee;

    public IReadOnlyCollection<string> Steps(string model, int record, int? employee)
        => employee is null ? [] : Of(model, record).Where(e => e.Employee == employee).Select(e => e.Step).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The record starts in the flow (a created one in the initial status, or one a test puts in a later status without the steps before it).</summary>
    public void Start(string model, int record, string status, int? employee) => _entries.Add(new Entry(model, record, null, null, status, employee, null));

    public void Take(string model, int record, string step, string? from, string to, int? employee, string? comment) => _entries.Add(new Entry(model, record, step, from, to, employee, comment));

    /// <summary>SCRUM-1399: the votes of the status a record stands in, one per role; <see cref="Ask"/> opens them anew and <see cref="Cast"/> writes one.</summary>
    public IReadOnlyList<VoteSlot> Votes(string model, int record) => _votes.GetValueOrDefault((model, record)) ?? [];
    public void Ask(string model, int record, IReadOnlyList<string> roles) => _votes[(model, record)] = roles.Select((r, i) => new VoteSlot(i + 1, "role:" + r, "Pending", null, null)).ToList();
    public void Cast(string model, int record, VoteSlot vote) => _votes[(model, record)][vote.Id - 1] = vote;

    /// <summary>The position as the engine reads it (<see cref="RecordFlowPosition"/>): the open step with its English name, whether the record started, and whether it is still under way.</summary>
    public Task<RecordPosition?> ReadAsync(RecordModel type, int id, CancellationToken ct)
    {
        if (!ShippedDefinitions.Exists("workflow", type.Key)) return Task.FromResult<RecordPosition?>(null);
        var status = Flow(type.Key).Status(Status(type.Key, id));
        var started = Started(type.Key, id);
        return Task.FromResult<RecordPosition?>(new RecordPosition(status?.Slug, status?.En ?? status?.Fa ?? status?.Slug, started, started && status is { Final: false }));
    }
}

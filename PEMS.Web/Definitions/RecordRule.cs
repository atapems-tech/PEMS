using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// Save rules of a model that read what a form rule cannot: thresholds the customer keeps as a settings row, and counts of other records. Roots: values (the
// record as it will be saved, after the computed fields), settings (the fields of the newest active row of the named settings model; a rule whose settings row
// is missing does not apply, so a customer who has not set a threshold is not blocked) and counts (each named count is the number of rows of a model with the
// fixed where, match (count field to this record's field) and parent (count lookup to this record's id; 0 while the record is new), the record itself left
// out). record.create, record.update and record.createFrom check the rules after the computed fields.

/// <summary>One named count of a rule.</summary>
public sealed record RecordRuleCount(string Name, string RecordModel, string? Parent, JsonObject? Match, JsonObject? Where)
{
    /// <summary>The class name of a mapped platform entity the count reads instead of a model (<c>match</c> and <c>where</c> then name its properties); null =
    /// a model.</summary>
    public string? Entity { get; init; }

    /// <summary>A field of this record that holds an employee id: the count is 1 when that employee is below the user who saves in the organization chart
    /// (directly or not), else 0.</summary>
    public string? Subordinate { get; init; }

    /// <summary><c>measure: "min" | "max"</c> with <c>of</c>, a field of the counted rows: that value instead of the number of rows; null when there is no
    /// row.</summary>
    public string? Measure { get; init; }
    public string? Of { get; init; }

    /// <summary><c>holder: { user, permission }</c>: 1 when the active user this record's field holds has a role with the permission, else 0.</summary>
    public string? HolderField { get; init; }
    public string? HolderRight { get; init; }
}

/// <summary>One save rule: refuse with <see cref="Message"/> when <see cref="When"/> holds.</summary>
public sealed record RecordRule(string When, JsonNode? Message, string? Field, string? Settings, IReadOnlyList<RecordRuleCount> Counts)
{
    /// <summary>Name to a lookup field of this record; the root <c>lookups.{name}</c> is the row it points to.</summary>
    public IReadOnlyDictionary<string, string> Lookups { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary><c>create</c> or <c>update</c> = the rule is checked only on that kind of save; null = on both.</summary>
    public string? On { get; init; }

    /// <summary><c>"missing": true</c> = the rule holds (refuses) when a lookup field it names holds a value whose row does not exist (the <c>when</c> is not
    /// read then).</summary>
    public bool Missing { get; init; }

    public IReadOnlyDictionary<string, string> Show { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The named role tests of the rule (root <c>holds</c>, <see cref="RecordRuleHolds"/>).</summary>
    public IReadOnlyList<RecordRuleHold> Holds { get; init; } = [];

    /// <summary>The rule set the rule belongs to: it is checked only by a write that names the set; null = checked by every write.</summary>
    public string? Set { get; init; }
}

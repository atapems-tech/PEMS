using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1007 (ADR-0015, ADR-0017): save rules of a record type that read what a form rule cannot: thresholds the customer keeps as a settings row, and counts of other records.
//   "rules": [ { "when": "values.visits < settings.minVisits", "message": { "fa": "...", "en": "..." }, "field": "visits", "settings": "services-settings" },
//              { "when": "counts.open >= settings.maxOpen", "message": { ... }, "settings": "services-settings",
//                "counts": { "open": { "recordType": "services-visit", "match": { "unit": "unit" }, "where": { "status": "open" } } } } ]
// A rule refuses the save when "when" holds (like a deny rule). Roots: values (the record as it will be saved, after the computed fields), settings (the fields of the newest active row of
// the named settings record type; a rule whose settings row is missing does not apply, so a customer who has not set a threshold is not blocked) and counts (each named count is the number of
// rows of a record type with the fixed where, match (count field to this record's field) and parent (count lookup to this record's id; 0 while the record is new), the record itself left out).
// record.create, record.update and record.createFrom check the rules after the computed fields; the refusal names the rule's field on the form when the form maps it. The customer changes the
// settings row like any record, without a release.
// SCRUM-1027: "lookups": { "group": "personGroupId" } gives lookups.group.*, the fields of the row a lookup field of this record points to (a per-group quota, a category's limit);
// a rule whose looked-up row is missing (the field is empty, or the row is gone) does not apply.
// SCRUM-1350: "set": "content" names a rule set. A rule of a set is asked only by a write that names the set ("rules": "content" on record.create and record.update), after the rules without a set, so the
// full check of a form, of a later step (submit) and of an import is written once in the model while the other writers of the table keep their own checks. A write that names a set no rule has is refused.
// SCRUM-1260: a model [m].[x] declares the same rules; its settings, counts and lookups may name models (m.y) and its names are slugs (values['due-date']).

/// <summary>One named count of a rule.</summary>
public sealed record RecordRuleCount(string Name, string RecordType, string? Parent, JsonObject? Match, JsonObject? Where)
{
    /// <summary>SCRUM-1250 (wave 2d): the class name of a mapped platform entity the count reads instead of a record type (<c>match</c> and <c>where</c> then name its properties); null = a record type.</summary>
    public string? Entity { get; init; }

    /// <summary>SCRUM-1080: a field of this record that holds an employee id: the count is 1 when that employee is below the user who saves in the organization chart (directly or not), else 0.</summary>
    public string? Subordinate { get; init; }

    /// <summary>SCRUM-1080: <c>measure: "min" | "max"</c> with <c>of</c>, a field of the counted rows: that value instead of the number of rows; null when there is no row.
    /// SCRUM-1383: <c>"list"</c>: the different values of the field, for a text that names the rows ("lines 1, 3"); an empty list when there is none.</summary>
    public string? Measure { get; init; }
    public string? Of { get; init; }

    /// <summary>SCRUM-1080: <c>holder: { user, permission }</c>: 1 when the active user this record's field holds has a role with the permission, else 0.</summary>
    public string? HolderField { get; init; }
    public string? HolderRight { get; init; }
}

/// <summary>One save rule: refuse with <see cref="Message"/> when <see cref="When"/> holds.</summary>
public sealed record RecordRule(string When, JsonNode? Message, string? Field, string? Settings, IReadOnlyList<RecordRuleCount> Counts)
{
    /// <summary>SCRUM-1027: name to a lookup field of this record; the root <c>lookups.{name}</c> is the row it points to.</summary>
    public IReadOnlyDictionary<string, string> Lookups { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (wave 2, P13): <c>create</c> or <c>update</c> = the rule is checked only on that kind of save; null = on both. SCRUM-1080: <c>delete</c> = the rule is checked by record.delete only.</summary>
    public string? On { get; init; }

    /// <summary>SCRUM-1250 (wave 2): <c>"missing": true</c> = the rule holds (refuses) when a lookup field it names holds a value whose row does not exist (the <c>when</c> is not read then).</summary>
    public bool Missing { get; init; }

    /// <summary>SCRUM-1080: the named values of the message (<see cref="MessageValues"/>).</summary>
    public IReadOnlyDictionary<string, string> Show { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (ERP round 1): the named role tests of the rule (root <c>holds</c>, <see cref="RecordRuleHolds"/>).</summary>
    public IReadOnlyList<RecordRuleHold> Holds { get; init; } = [];

    /// <summary>SCRUM-1350: the rule set the rule belongs to: it is checked only by a write that names the set; null = checked by every write.</summary>
    public string? Set { get; init; }
}

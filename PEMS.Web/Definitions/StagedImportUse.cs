using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Shared.Search;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the parts of the staged import for a file whose rows are movements of a master row, not master rows (a receipt sheet, a ledger): the same master row stands on
// many lines, so a line is matched to the record that is already there (or that an earlier line of the file makes), nothing of that record changes, and each committed line posts its own
// quantities. All of it is data of the import profile (the parameters of record.import.stage); no module, model, table or field name is known here.
//   existing: { mode: "use", match: [ { field, how: "same" | "near" } ] }   the existing record of a line: the first target row whose field holds the line's text (same: without case and
//                                                                           runs of spaces; near: also when one text starts with the other, the best scoring one), then the identity key.
//                                                                           Mode use: the record is left as it is and the line is committed against it.
//   inFileDuplicate: "use"                                                  a line that repeats an earlier one is committed against the record the first one made.
//   post: { refuse, legs }                                                  a quantity posting (the record.post object) run for every committed line, in the line's savepoint:
//                                                                           record = the written (or used) record, posted = the staged values plus batchId and stagedRowId.
//   taken: { field: template }                                              a NEW record whose field is empty, or holds a value a target row already has, takes the template
//                                                                           ({staged.id} is the staged line, any other name a value of the line).
//   cells: { exact: { header: name }, names: { normalised header: name },   every filled cell of a line is kept in its staged row ($cells: column, header, name, value); name is the
//            ignore: "characters" }                                         stable name of the header (exact text first, then the normalised header without the ignored
//                                                                           characters), null when it has none.
//   sheets.nameFrom: form field                                             when the form gives a sheet name, that sheet is read (else the profile's mode).
//   lookups.<field>.codeNormalizer: normalizer                              the code of each candidate is normalised before it is compared (a prefix the file does not write).
//   normalizers "capture:<regex>", "date" and "number"                      the first group of the pattern that matched (else empty); a date text as ISO (a y/m/d with a year
//                                                                           between 1300 and 1500 is read as a Jalali date), empty when it is no date; a number text without
//                                                                           group marks (1,250.5 gives 1250.5), empty when it is no number.
public static class StagedImportUse
{
    public const string Mode = "use";
    public const string CellsKey = "$cells";
    public const string StagedId = "staged.id";
    public const string CapturePrefix = "capture:";

    /// <summary>Whether the profile finds the existing record by a field's text (<c>existing.match</c>).</summary>
    public static bool Matches(JsonObject p) => (p["existing"] as JsonObject)?["match"] is JsonArray { Count: > 0 };

    /// <summary>The place of an existing record that has no identity key of its own, or whose key another record holds (it is found by <c>existing.match</c> only).</summary>
    public static string Unkeyed(int id) => "\u0001" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary><c>sheets.nameFrom</c>: the sheet name the form gives, or null when it gives none.</summary>
    public static string? SheetFrom(JsonObject p, IReadOnlyDictionary<string, string?> values)
        => EntityJson.Str((p["sheets"] as JsonObject)?["nameFrom"]) is { } field && values.GetValueOrDefault(field) is { } name && !string.IsNullOrWhiteSpace(name) ? name.Trim() : null;

    /// <summary>The cells a profile keeps (<c>cells</c>), by sheet and source row, from what the reader read.</summary>
    public sealed class Kept
    {
        private readonly JsonObject spec;
        private readonly Dictionary<string, IReadOnlyList<string>?> headers;
        private readonly Dictionary<(string Sheet, int Row), IReadOnlyDictionary<string, string>> cells;

        private Kept(JsonObject spec, StagedImportReader.Result read)
        {
            this.spec = spec;
            headers = read.Sheets.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Headers, StringComparer.Ordinal);
            cells = read.Rows.GroupBy(r => (r.Sheet, r.RowNumber)).ToDictionary(g => g.Key, g => g.First().Cells);
        }

        public static Kept? From(JsonObject? spec, StagedImportReader.Result read) => spec is null ? null : new Kept(spec, read);

        public JsonArray? Of(string sheet, int row) => Cells(spec, headers.GetValueOrDefault(sheet), cells.GetValueOrDefault((sheet, row)));
    }

    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The text two values are compared by: trimmed, runs of spaces made one, lower case.</summary>
    public static string Key(object? value) => MultiSpace.Replace((value is null or DBNull ? "" : EntityJson.Show(value)).Trim(), " ").ToLowerInvariant();

    /// <summary>Whether the profile commits a line against the record that is already there (<c>existing</c> mode <c>use</c>).</summary>
    public static bool Uses(JsonObject p) => (p["existing"] is JsonObject o ? EntityJson.Str(o["mode"]) : EntityJson.Str(p["existing"])) == Mode;

    /// <summary>The existing records of a profile's <c>existing.match</c>, prepared once: each rule's text of every record, in the order of the record ids.</summary>
    public sealed class Pool
    {
        private sealed record Entry(StagedImportClassifier.ExistingTarget Target, string Text);
        private readonly List<(string Field, bool Near, List<Entry> Entries)> rules = [];

        public Pool(JsonNode? existing, IEnumerable<StagedImportClassifier.ExistingTarget>? targets)
        {
            var ordered = (targets ?? []).OrderBy(t => t.Id).ToList();
            foreach (var rule in ((existing as JsonObject)?["match"] as JsonArray ?? []).OfType<JsonObject>())
                if (EntityJson.Str(rule["field"]) is { } field)
                    rules.Add((field, EntityJson.Str(rule["how"]) == "near",
                        ordered.Select(t => new Entry(t, Key(t.Values.GetValueOrDefault(field)))).Where(e => e.Text.Length > 0).ToList()));
        }

        public bool Any => rules.Count > 0;

        /// <summary>The record a line stands for: the first rule that finds one decides.</summary>
        public StagedImportClassifier.ExistingTarget? Find(IReadOnlyDictionary<string, object?> row)
        {
            foreach (var (field, near, entries) in rules)
            {
                var text = Key(row.GetValueOrDefault(field));
                if (text.Length == 0) continue;
                var hit = near ? DocumentNumberMatcher.FindBestMatch(entries, text, e => e.Text) : entries.FirstOrDefault(e => e.Text == text);
                if (hit is not null) return hit.Target;
            }
            return null;
        }
    }

    /// <summary>Normalizer <c>capture:&lt;regex&gt;</c>: the first group that matched with a value, the whole match of a pattern without groups, else empty.</summary>
    public static string Capture(string value, string pattern)
    {
        try
        {
            var m = Regex.Match(value, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
            if (!m.Success) return "";
            if (m.Groups.Count == 1) return m.Value;
            for (var i = 1; i < m.Groups.Count; i++)
                if (m.Groups[i].Success && m.Groups[i].Length > 0) return m.Groups[i].Value;
            return "";
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException) { return ""; }
    }

    /// <summary>Normalizer <c>number</c>: a number text in the invariant form, without group marks; a text that is no number is empty.</summary>
    public static string NumberText(string value)
        => decimal.TryParse(value.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var number) ? number.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>Normalizer <c>date</c>: a date text as ISO; year/month/day with a year between 1300 and 1500 is a Jalali date; a text that is no date is empty.</summary>
    public static string DateText(string value)
    {
        var t = value.Trim();
        if (t.Length == 0) return "";
        var parts = t.Split('/', '-');
        if (parts.Length == 3 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var y) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var d) && y is > 1300 and < 1500)
        {
            if (m is < 1 or > 12 || d is < 1 or > 31) return "";
            try { return new PersianCalendar().ToDateTime(y, m, d, 0, 0, 0, 0).ToString("s", CultureInfo.InvariantCulture); }
            catch (ArgumentException) { return ""; }
        }
        return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date.ToString("s", CultureInfo.InvariantCulture) : "";
    }

    /// <summary>The filled cells of a line for its staged row (<c>cells</c> of the profile): column number, header text as written, its stable name (or null) and the value.</summary>
    public static JsonArray? Cells(JsonObject? spec, IReadOnlyList<string>? headers, IReadOnlyDictionary<string, string>? cells)
    {
        if (spec is null || headers is null || cells is null) return null;
        var exact = spec["exact"] as JsonObject;
        var names = spec["names"] as JsonObject;
        var ignore = EntityJson.Str(spec["ignore"]) ?? "";
        string Normal(string header) => new(StagedImportReader.NormaliseHeader(header).Where(ch => !ignore.Contains(ch)).ToArray());
        var list = new JsonArray();
        for (var c = 1; c <= headers.Count; c++)
        {
            var header = headers[c - 1];
            if (string.IsNullOrEmpty(header) || !cells.TryGetValue(c.ToString(CultureInfo.InvariantCulture), out var value) || value.Length == 0) continue;
            var name = (exact is not null && exact.TryGetPropertyValue(header, out var e) ? EntityJson.Str(e) : null)
                ?? (names is not null && names.TryGetPropertyValue(Normal(header), out var n) ? EntityJson.Str(n) : null);
            list.Add(new JsonObject { ["column"] = c, ["header"] = header, ["name"] = name, ["value"] = value });
        }
        return list;
    }

    /// <summary>The candidates of a lookup with their code normalised by the lookup's <c>codeNormalizer</c>.</summary>
    public static IReadOnlyList<StagedImportClassifier.LookupCandidate> Normalised(IReadOnlyList<StagedImportClassifier.LookupCandidate> candidates, JsonObject spec)
        => EntityJson.Str(spec["codeNormalizer"]) is { } normalizer
            ? candidates.Select(c => c.Code is null ? c : c with { Code = StagedImportParser.Normalize(c.Code, normalizer) }).ToList()
            : candidates;

    /// <summary>
    /// <c>taken</c>: before a new record is written, a field of it that is empty, or whose value a target row already holds, takes its template. The check reads the live table inside
    /// the commit's transaction, so a value an earlier line of the same commit wrote counts as taken.
    /// </summary>
    public static async Task TakenAsync(PEMSDbContext db, RecordType target, JsonObject? taken, Dictionary<string, object?> row, Func<string, object?> token, CancellationToken ct)
    {
        if (taken is null) return;
        foreach (var (name, node) in taken)
        {
            if (RecordFields.Of(target, name) is not { } field || EntityJson.Str(node) is not { } template) continue;
            var current = row.GetValueOrDefault(field.Name);
            var free = current is not (null or "") && Convert.ToInt32(await RecordDb.ScalarAsync(db,
                $"SELECT COUNT(*) FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, field.Name)} = @p0;", [current], ct) ?? 0, CultureInfo.InvariantCulture) == 0;
            if (!free) row[field.Name] = StagedImportTemplates.Text(template, token);
        }
    }

    /// <summary>The values a posting of a line reads as <c>posted</c>: the staged values (texts), the batch and the staged line.</summary>
    public static Dictionary<string, string?> Posted(JsonObject payload, int batchId, int stagedId)
    {
        var posted = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, node) in payload)
            if (node is null) posted[name] = null;
            else if (node is JsonValue v) posted[name] = v.ToString();
        posted["batchId"] = batchId.ToString(CultureInfo.InvariantCulture);
        posted["stagedRowId"] = stagedId.ToString(CultureInfo.InvariantCulture);
        return posted;
    }

    /// <summary>The check of these properties in a profile, each refused at its pointer.</summary>
    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        void Bad(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        static bool TextMap(JsonNode? n) => n is JsonObject o && o.All(x => !string.IsNullOrWhiteSpace(EntityJson.Str(x.Value)));

        if (p["existing"] is JsonObject existing && existing["match"] is { } match)
        {
            if (match is not JsonArray rules || rules.Count == 0) Bad("/existing/match", "existing.match is a list of { field, how }.");
            else
                for (var i = 0; i < rules.Count; i++)
                {
                    var at = $"/existing/match/{i}";
                    if (rules[i] is not JsonObject rule || EntityJson.Str(rule["field"]) is not { } field) { Bad(at, "A match rule is { field, how }."); continue; }
                    RecordFields.CheckNames([field], at + "/field", errors);
                    if (rule["how"] is { } how && EntityJson.Str(how) is not ("same" or "near")) Bad(at + "/how", "how is same or near.");
                    foreach (var x in rule) if (!CatalogInputs.Of("import.profile.matchRule").Contains(x.Key)) errors.Add(new($"{at}/{x.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of a match rule."));
                }
        }
        if (p["post"] is { } post) RecordPosting.Check(post, "/post", errors, action: false);
        if (p["taken"] is { } taken)
        {
            if (!TextMap(taken)) Bad("/taken", "taken maps a field to the template it takes when its value is empty or already held.");
            else RecordFields.CheckNames(((JsonObject)taken).Select(x => x.Key), "/taken", errors);
        }
        if (p["cells"] is { } cells)
        {
            if (cells is not JsonObject c || c.Any(x => !CatalogInputs.Of("import.profile.cells").Contains(x.Key) || (x.Key == "ignore" ? EntityJson.Str(x.Value) is null : !TextMap(x.Value))))
                Bad("/cells", "cells is { exact: { header: name }, names: { normalised header: name }, ignore: characters }.");
        }
        if (p["sheets"] is JsonObject sheets && sheets["nameFrom"] is { } nameFrom && string.IsNullOrWhiteSpace(EntityJson.Str(nameFrom))) Bad("/sheets/nameFrom", "sheets.nameFrom is the form field that names the sheet.");
        if (p["lookups"] is JsonObject lookups)
            foreach (var (field, spec) in lookups)
                if (spec is JsonObject l && l["codeNormalizer"] is { } normalizer && string.IsNullOrWhiteSpace(EntityJson.Str(normalizer))) Bad($"/lookups/{field}/codeNormalizer", "codeNormalizer is a normalizer (trim, upper, capture:...).");
    }
}

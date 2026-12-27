using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the values a refusal text of a definition shows, the same words wherever a definition refuses (save rules, guards, unique rules, deny rules, refuse lists of
// steps and postings):
//   "message": { "en": "Only a sent letter is archived; this one is {row.status}.", "fa": "..." }
//   {name}           a field of the record the rule is about (or a name of "show")
//   {root.name}      a value of a root the condition reads: row, values, user, counts, line, balance ...
//   {= expression}   worked out over those roots: "{= counts.ordered - values.received}"
// A choice or a status shows its title in the language of the text. What the reader may not read is empty in the text, the condition still reads it; without a
// known reader only the fields every reader of the model may read are shown. An unknown {name} stays as it is, so a text without a slot reads as before.
public static class RefusalTexts
{
    private static readonly Regex Slot = new(@"\{(?:=(?<expression>[^{}]{1,400})|(?:(?<root>[a-z][A-Za-z0-9]{0,39})\.)?(?<name>[A-Za-z][A-Za-z0-9-]{0,63}))\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool HasSlots(TranslatableText text) => text.Texts.Any(t => Slot.IsMatch(t.Value));

    /// <summary>The definition check of a refusal text: fa and en, and every expression and root of its slots is one the refusal has.</summary>
    public static void Check(JsonNode? message, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        DataSourceDefinitionKind.CheckLabel(message, at, errors);
        foreach (var slot in (message as JsonObject ?? []).Select(t => Str(t.Value)).OfType<string>().SelectMany(t => Slot.Matches(t)))
            if (slot.Groups["expression"] is { Success: true } expression)
            {
                errors.CheckExpression(expression.Value, roots, at);
            }
            else if (slot.Groups["root"] is { Success: true } root && !roots.Contains(root.Value))
                errors.Add(new(at, "unknown-variable", "Def_Err_Expression", $"'{root.Value}' is not a root of this text; it has {string.Join(", ", roots)}."));
    }

    /// <summary>
    /// The text with its slots filled; <paramref name="main"/> is the root a {name} belongs to, <paramref name="hidden"/> the names of each root the reader may
    /// not read (a slot that reads one is empty),
    /// <paramref name="type"/> the model whose choices show their titles. Pure.
    /// </summary>
    public static TranslatableText Fill(TranslatableText text, IReadOnlyDictionary<string, object?> roots, string main,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null, RecordType? type = null)
    {
        if (!HasSlots(text)) return text;
        return TranslatableText.From(text.Texts.Select(t => KeyValuePair.Create(t.Key, (string?)Slot.Replace(t.Value, slot =>
        {
            if (slot.Groups["expression"] is { Success: true } expression) return Worked(expression.Value, roots, Clock.Now, hidden);
            var (root, name) = (slot.Groups["root"] is { Success: true } named ? named.Value : main, slot.Groups["name"].Value);
            if (!roots.TryGetValue(root, out var held)) return slot.Value;
            object? value = null;
            if ((held as IReadOnlyDictionary<string, object?>)?.TryGetValue(name, out value) != true && !slot.Groups["root"].Success) return slot.Value;
            if (hidden?.GetValueOrDefault(root)?.Contains(name) == true) return "";
            return type?.Field(name)?.Choices?.FirstOrDefault(c => c.Value == value as string)?.Title(t.Key) ?? Show(value);
        }))));
    }

    /// <summary>The text with <c>{name}</c> filled from one row of values; as it is without a row.</summary>
    public static TranslatableText Fill(TranslatableText text, IReadOnlyDictionary<string, object?>? row)
        => row is null ? text : Fill(text, new Dictionary<string, object?>(StringComparer.Ordinal) { ["values"] = row }, "values");

    /// <summary>An expression of a text as the text shows it; nothing when it cannot be worked out or reads a hidden name (a part of a sum would be a wrong
    /// number).</summary>
    public static string Worked(string expression, IReadOnlyDictionary<string, object?> roots, DateTime now,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
    {
        try
        {
            var compiled = ExpressionCompiler.Compile(expression, roots.Keys.ToList());
            foreach (var (root, names) in hidden ?? new Dictionary<string, IReadOnlySet<string>>())
                if (names.Count > 0 && (compiled.Reads(root, out var whole).Any(names.Contains) || whole)) return "";
            return Show(compiled.Evaluate(new ExpressionContext(roots, now)));
        }
        catch (ExpressionException) { return ""; }
    }

    /// <summary>The text filled for the signed-in user; <paramref name="type"/> is the model of the roots row and values.</summary>
    public static async Task<TranslatableText> FillAsync(IServiceProvider services, RecordType type, TranslatableText text,
        IReadOnlyDictionary<string, object?> roots, string main, CancellationToken ct)
    {
        if (!HasSlots(text)) return text;
        var hidden = await HiddenAsync(services, type, ct);
        return Fill(text, roots, main, new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal) { ["row"] = hidden, ["values"] = hidden },
            await TitledAsync(services, type, ct));
    }

    /// <summary>The message of the first <paramref name="deny"/> rule that holds for the stored row, the posted values and the user, filled; null when none
    /// does.</summary>
    public static async Task<TranslatableText?> DeniedAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonNode? deny,
        IReadOnlyDictionary<string, object?>? row, ActionInvocation invocation,
        CancellationToken ct)
    {
        if (deny is not JsonArray) return null;
        var user = await FlowUser.ForDenyAsync(services, db, deny, invocation.UserName, invocation.Roles, ct);
        var shown = RecordPosting.Shown(row);
        return EntityJson.Denied(deny, shown, invocation.Values, user) is { } text
            ? await FillAsync(services, type, text, DenyRoots(shown, invocation.Values, user), "row", ct) : null;
    }

    /// <summary>The roots of a deny rule as its text shows them.</summary>
    public static Dictionary<string, object?> DenyRoots(IReadOnlyDictionary<string, object?>? row, IReadOnlyDictionary<string, string?> values, FlowUser user)
        => new(StringComparer.Ordinal)
        { ["row"] = row ?? new Dictionary<string, object?>(), ["values"] = values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal),
            ["user"] = user.Root() };

    /// <summary>The fields a text may not show the signed-in user of the record they act on: those of other roles, or all of them for a user who may not read
    /// the model.</summary>
    public static async Task<IReadOnlySet<string>> HiddenAsync(IServiceProvider services, RecordType type, CancellationToken ct)
    {
        var roles = services.GetService<ICurrentUserContext>()?.Roles ?? [];
        return roles.Count == 0 || await RecordAccess.CanReadAsync(services, type, roles, ct) ? type.HiddenFrom(roles) : All(type);
    }

    /// <summary>
    /// The same of a row another model holds (a looked-up row, a balance, a settings row): all of them when the user does not see the row <paramref name="id"/>
    /// either, and without a known user when the model has a rule for its rows.
    /// </summary>
    public static async Task<IReadOnlySet<string>> HiddenOfAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int? id, string? userName,
        CancellationToken ct)
    {
        var roles = services.GetService<ICurrentUserContext>()?.Roles ?? [];
        var seen = roles.Count == 0 ? type is { RowAccess: null, RowGrant: null }
            : await RecordAccess.ReaderAsync(services, type, null, roles, ct) is { } reader
                && (id is { } one ? await RecordRowAccess.CanSeeAsync(db, reader, one, roles, userName, ct) : RecordRowAccess.Reaches(reader, roles));
        return seen ? type.HiddenFrom(roles) : All(type);
    }

    private static IReadOnlySet<string> All(RecordType type) => RecordFields.All(type).ToHashSet(StringComparer.Ordinal);

    /// <summary>The model with the statuses of its flow as the choices of its status field, so a text shows their titles.</summary>
    public static async Task<RecordType> TitledAsync(IServiceProvider services, RecordType type, CancellationToken ct)
        => services.GetService<IDefinitionStore>() is not null && await ModelFlows.ForAsync(services, type, ct) is { } flow
            && ModelFlow.StatusField(type) is { } status
            ? type with { Fields = [.. type.Fields.Select(f => f == status
                ? f with { Choices = [.. flow.Statuses.Select(s => new RecordChoice(s.Slug, s.En, s.Fa))] } : f)] }
            : type;

    /// <summary>The refusal of a row that is gone or that the user does not see; it names the model.</summary>
    public static ActionOutcome NotFound(this RecordType type)
    {
        string Of(string language) => type.Title?.Texts.GetValueOrDefault(language) is { Length: > 0 } title ? title + ": " : "";
        return ActionOutcome.Refused(Msg(Of("en") + "The record no longer exists.", Of("fa") + "رکورد دیگر وجود ندارد."));
    }

    /// <summary>The record is not as it was when it was read: another user or a second click came first.</summary>
    public static readonly TranslatableText Stale = Msg(
        "The record was changed meanwhile; reload and try again.", "رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید.");

    public static readonly TranslatableText NotSetUp = Msg("The action is not set up.", "کنش درست تنظیم نشده است.");
    public static readonly TranslatableText NotPermitted = Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.");
    public static readonly TranslatableText Gone = Msg("The record no longer exists.", "رکورد دیگر وجود ندارد.");
    public static readonly TranslatableText Missing = Msg("The record is missing.", "رکورد مشخص نیست.");
    public static readonly TranslatableText NotValid = Msg("The value is not valid.", "مقدار معتبر نیست.");
    public static readonly TranslatableText Required = Msg("This field is required.", "این فیلد الزامی است.");
    public static readonly TranslatableText Exists = Msg("This already exists.", "این مورد از قبل وجود دارد.");
    public static readonly TranslatableText InUse = Msg("This record is in use and cannot be deleted.", "این رکورد در حال استفاده است و حذف نمی‌شود.");

    /// <summary>The refusal under the separation of duties: the reason the decision gives, else the standard one.</summary>
    public static TranslatableText Sod(AccessDecision decision) => string.IsNullOrWhiteSpace(decision.Detail)
        ? Msg("Under the separation-of-duties policy you may not do this.", "طبق سیاست تفکیک وظایف، این اقدام برای شما مجاز نیست.")
        : TranslatableText.Literal(decision.Detail);

    /// <summary>The refusal of a step that does not leave the record's status, for a caller that has no record.</summary>
    public static TranslatableText NotAvailable { get;
        } = Msg("This step is not available at the record's current status.", "این گام در وضعیت فعلی رکورد در دسترس نیست.");

    /// <summary>
    /// The refusal of <paramref name="steps"/> for a record in <paramref name="current"/>: it names the status and the statuses a step leaves, by their titles.
    /// Without them for a user who may not read the status, and for a step the flow does not have.
    /// </summary>
    public static async Task<TranslatableText> NotAvailableAsync(this ModelFlow flow, IServiceProvider services, RecordType type, string? current,
        IReadOnlyCollection<string> steps, CancellationToken ct)
    {
        var from = flow.Transitions.Where(t => !t.Retired && steps.Contains(t.Slug, StringComparer.Ordinal)).SelectMany(t => t.From)
            .Distinct(StringComparer.Ordinal)
            .Select(flow.Status).OfType<FlowStatus>().Where(s => !s.Retired).ToList();
        if (from.Count == 0 || ModelFlow.StatusField(type) is not { } field || (await HiddenAsync(services, type, ct)).Contains(field.Name))
            return NotAvailable;
        string Titles(string culture, string comma) => string.Join(comma, from.Select(s => $"«{s.Title(culture)}»"));
        string Now(string culture) => flow.Status(current)?.Title(culture) ?? current ?? "";
        return Msg($"This step is not available at the status «{Now("en")}» of the record; it is taken from {Titles("en", ", ")}.",
            $"این گام در وضعیت فعلی رکورد، «{Now("fa")}»، در دسترس نیست؛ از وضعیت {Titles("fa", "، ")} انجام می‌شود.");
    }

    /// <summary>Several refusals as one text, each once, in their order (a joined one counts by its parts); null for none.</summary>
    public static TranslatableText? Join(IEnumerable<TranslatableText?> texts)
    {
        var told = texts.OfType<TranslatableText>().Where(t => !t.IsEmpty).Distinct().ToList();
        if (told.Count < 2) return told.FirstOrDefault();
        return TranslatableText.From(told.SelectMany(t => t.Texts.Keys).Distinct(StringComparer.Ordinal)
            .Select(language => KeyValuePair.Create(language,
                (string?)string.Join(" | ", told.SelectMany(t => t.Texts.GetValueOrDefault(language)?.Split(" | ") ?? []).Where(t => t.Length > 0)
                .Distinct()))));
    }

    /// <summary>A value as a text shows it: a list with commas, nothing for none.</summary>
    public static string Show(object? value) => RecordValues.Shown(value) switch
    {
        string text => text,
        System.Collections.IEnumerable list => string.Join(", ", list.Cast<object?>().Select(Show)),
        var one => EntityJson.Show(one),
    };
}

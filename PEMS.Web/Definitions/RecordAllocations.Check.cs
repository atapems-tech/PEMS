using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

// the definition check of the allocation effects (shape only; the models and fields are checked when an effect runs: not set up refuses the step)
public static partial class RecordAllocations
{
    /// <summary>The definition check of one effect of these kinds.</summary>
    public static void Validate(JsonObject effect, string at, List<DefinitionFieldError> errors)
    {
        var kind = Str(effect["kind"]);
        if (kind == "settle")
        {
            if (!Slug.IsValid(Str(effect["to"]))) errors.Required(at + "/to", "settle names the status the record lands in (a slug).");
            var none = effect["none"] as JsonObject;
            CheckLines(none, at + "/none", errors);
            CheckExpression(none?["when"], at + "/none/when", errors);
            return;
        }
        if (kind != "release")
        {
            var lines = effect["lines"] as JsonObject;
            CheckLines(lines, at + "/lines", errors);
            CheckExpression(lines?["quantity"], at + "/lines/quantity", errors);
        }
        CheckBalance(effect["balance"] as JsonObject, at + "/balance", errors);
        CheckAllocation(effect["allocation"] as JsonObject, at + "/allocation", errors);
        if (effect["ledger"] is JsonObject ledger)
        {
            if (!IsModelName(ledger["model"])) errors.Required(at + "/ledger/model", "The ledger model as module.model.");
            CheckValues(ledger["values"], at + "/ledger/values", errors);
        }
        if (kind == "consume" && !Slug.IsValid(Str(effect["lines"]?["issued"])))
            errors.Required(at + "/lines/issued", "lines.issued names the line's field that counts what was taken.");
    }

    private static void CheckExpression(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        var roots = string.Join(", ", Roots);
        if (Str(node) is not { Length: > 0 } text) { errors.Required(at, "An expression over " + roots + "."); return; }
        try { ExpressionCompiler.Compile(text, Roots); }
        catch (ExpressionException e) { errors.Add(new(at, "expression", "Def_Err_Expression", "Not a valid expression over " + roots + ": " + e.Message)); }
    }

    /// <summary>Checks an object of fields of a written row, each to an expression.</summary>
    private static void CheckValues(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject values) { errors.WrongType(at, "An object: a field of the written row to an expression."); return; }
        foreach (var (slug, value) in values)
        {
            if (!Slug.IsValid(slug)) errors.InvalidName($"{at}/{slug}", "A value names a field by its slug.");
            CheckExpression(value, $"{at}/{slug}", errors);
        }
    }

    /// <summary>Checks which child rows of the record are meant.</summary>
    private static void CheckLines(JsonObject? lines, string at, List<DefinitionFieldError> errors)
    {
        if (lines is null || !IsModelName(lines["model"])) errors.Required(at + "/model", "The child model as module.model.");
        if (!Slug.IsValid(Str(lines?["parent"]))) errors.Required(at + "/parent", "The child's lookup to this record (a slug).");
        if (lines?["where"] is not (null or JsonObject)) errors.WrongType(at + "/where", "where is an object of fixed values.");
    }

    private static void CheckBalance(JsonObject? balance, string at, List<DefinitionFieldError> errors)
    {
        if (balance is null) { errors.Required(at, "balance names the balance model, its match and its on-hand and reserved fields."); return; }
        if (!IsModelName(balance["model"])) errors.Required(at + "/model", "The balance model as module.model.");
        if (balance["match"] is not JsonObject { Count: > 0 } match) errors.Required(at + "/match", "match: a field of the balance row to an expression.");
        else CheckValues(match, at + "/match", errors);
        foreach (var name in new[] { "onHand", "reserved" })
            if (!Slug.IsValid(Str(balance[name]))) errors.Required($"{at}/{name}", $"{name} names a number field of the balance model.");
    }

    private static void CheckAllocation(JsonObject? allocation, string at, List<DefinitionFieldError> errors)
    {
        if (allocation is null) { errors.Required(at, "allocation names the allocation model and its fields."); return; }
        if (!IsModelName(allocation["model"])) errors.Required(at + "/model", "The allocation model as module.model.");
        foreach (var name in new[] { "line", "parent", "quantity", "consumed", "status" })
            if (!Slug.IsValid(Str(allocation[name]))) errors.Required($"{at}/{name}", $"{name} names a field of the allocation model.");
        foreach (var name in new[] { "active", "partial", "full", "released" })
            if (Str(allocation["statuses"]?[name]) is not { Length: > 0 })
                errors.Required($"{at}/statuses/{name}", $"statuses.{name} is the stored text of that allocation status.");
        CheckValues(allocation["values"], at + "/values", errors);
    }
}

using System.Text.Json;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Web.Api;

/// <summary>What the save of a model takes: <paramref name="Map"/> is the posted name of each field it writes (null: the save is an action of its own and
/// judges the names itself).</summary>
public sealed record ModelSave(IReadOnlyDictionary<string, string>? Map, RecordModel? Type)
{
    private const string Active = "is-active";

    /// <summary>The answer of the security key to a request that asked for it (<see cref="ApiProblem.ConfirmSignIn"/>); never a field.</summary>
    public const string Confirmation = "webAuthnAssertionJson";

    /// <summary>The values of a body that holds the whole row, as a create and a PUT send it: what only the engine writes is left out. On a change
    /// (<paramref name="replaces"/>) a field the body does not name is emptied, except one the user may not write or does not see.</summary>
    public ModelBody Whole(JsonElement body, ApiListNames? shown, bool replaces, IReadOnlyCollection<string> roles)
    {
        var read = ModelBody.Read(body);
        if (Map is null) { read.Values.Remove(ModelApi.AllowedActions); return read; }
        foreach (var name in read.Values.Keys.Where(n => !Takes(n)).ToList())
        {
            if (name != ModelApi.AllowedActions && shown?.Fields?.Contains(name) != true) read.Errors.Add(Unknown(name));
            read.Values.Remove(name);
        }
        if (!replaces) return read;
        foreach (var (name, field) in Map.Where(m => m.Value != Active && shown?.Fields?.Contains(m.Value) != false))
            if (Type?.Field(field)?.CanWrite(roles) == true) read.Values.TryAdd(name, null);
        return read;
    }

    /// <summary>The values of a JSON merge patch: a field it does not name stays, null empties it, and a name the save does not write is an error.</summary>
    public ModelBody Patch(JsonElement body, ApiListNames? shown)
    {
        var read = ModelBody.Read(body);
        foreach (var name in Map is null ? [] : read.Values.Keys.Where(n => !Takes(n)).ToList())
            read.Errors.Add(name == ModelApi.AllowedActions || shown?.Fields?.Contains(name) == true
                ? new ApiFieldError("/" + name, "read-only", null, $"'{name}' cannot be changed here.") : Unknown(name));
        return read;
    }

    private bool Takes(string name) => name == Confirmation || Map!.ContainsKey(name);

    private static ApiFieldError Unknown(string name)
        => new("/" + name, "unknown-property", "Api_Err_UnknownProperty", $"'{name}' is not a property of this resource.");
}

/// <summary>The values of a JSON body by name, as the actions read them, and what is wrong with it.</summary>
public sealed record ModelBody(Dictionary<string, string?> Values, List<ApiFieldError> Errors)
{
    /// <summary>Whether the body is larger than an action takes.</summary>
    public bool TooLarge { get; private init; }

    public static ModelBody Empty => new([], []);

    public static ModelBody Read(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return new([], [new ApiFieldError("", "invalid-body", "Api_Err_InvalidBody", "The body must be a JSON object.")]);
        var (values, refusal) = ActionValues.FromJson(body);
        var nested = body.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object)
            .Select(p => new ApiFieldError("/" + p.Name, "wrong-type", null, $"'{p.Name}' takes a value, not an object."));
        return new(values, nested.ToList()) { TooLarge = refusal is not null };
    }
}

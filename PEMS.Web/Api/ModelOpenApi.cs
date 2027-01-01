using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using PEMS.Application.Definitions;
using PEMS.Web.Api.V1;
using PEMS.Web.Definitions;

namespace PEMS.Web.Api;

/// <summary>The models in the API document. The code knows one set of paths, <c>/{module}/{model}</c>; the document a user asks has in its place the paths of
/// every published model, with the fields, the actions and the steps the user may see and take. Without a definition store the one set stays.</summary>
public static class ModelOpenApi
{
    private const string Root = "/" + ApiControllerBase.Prefix + "/{module}/{model}", StepPart = "{step}", Json = "application/json";

    public static async Task DescribeModels(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        var services = context.ApplicationServices;
        if (services.GetService<IDefinitionStore>() is null) return;
        var general = document.Paths.Where(p => p.Key.StartsWith(Root, StringComparison.Ordinal)).ToList();
        foreach (var path in general) document.Paths.Remove(path.Key);
        var api = services.GetRequiredService<ModelApi>();
        foreach (var type in (await services.GetRequiredService<RecordModelRegistry>().ModelsAsync(ct)).OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var (module, model) = (type.Module, type.Key[(type.Module.Length + 1)..]);
            if (ModelApi.KeyOf(module, model) is null || await api.NamesAsync(type.Key, ct) is not { } names
                || !await api.MayAsync(ModelApi.Rows, type.Key, null, ct)) continue;   // who may not read a row cannot change it either
            var described = new Described(document, type.Key, module, new OpenApiSchemaReference(type.Key, document));
            foreach (var (path, item) in general)
            {
                var own = new OpenApiPathItem();
                foreach (var (method, operation) in item.Operations ?? [])
                    if (await ShownAsync(api, type.Key, ActionOf(operation), ct)) own.AddOperation(method, described.Copy(operation, ActionOf(operation)));
                if (own.Operations is not { Count: > 0 }) continue;
                described.Add(path.Replace("{module}", module, StringComparison.Ordinal).Replace("{model}", model, StringComparison.Ordinal), own,
                    path.EndsWith(StepPart, StringComparison.Ordinal) ? await api.StepNamesAsync(type.Key, ct) : null);
            }
            if (described.Any) document.AddComponent(type.Key, await SchemaAsync(api, type, names, ct));
        }
    }

    private static string ActionOf(OpenApiOperation operation) => operation.OperationId![(operation.OperationId!.IndexOf('_') + 1)..];

    /// <summary>Whether the model offers the action and the user may ask it, as the controller decides both.</summary>
    private static async Task<bool> ShownAsync(ModelApi api, string key, string action, CancellationToken ct)
    {
        var runs = typeof(ModelApiController).GetMethod(action)!.GetCustomAttribute<ModelPermissionAttribute>()!.Runs;
        var create = action == nameof(ModelApiController.Create);
        var offered = runs switch
        {
            ModelApi.Rows => true,
            ModelApi.Save => await api.SaveAsync(key, create, ct) is not null,
            _ => await api.ExistsAsync(runs, key, ct),
        };
        return offered && await api.MayAsync(runs, key, create ? null : "1", ct);
    }

    /// <summary>The paths of one model in the document.</summary>
    private sealed class Described(OpenApiDocument document, string key, string module, IOpenApiSchema row)
    {
        public bool Any { get; private set; }

        /// <summary>Adds the path; for the path of a step one for each of <paramref name="steps"/>.</summary>
        public void Add(string path, OpenApiPathItem item, IReadOnlyList<string>? steps)
        {
            Any = true;
            if (steps is null) { document.Paths[path] = item; return; }
            foreach (var step in steps)
            {
                var own = new OpenApiPathItem();
                foreach (var (method, operation) in item.Operations!)
                    own.AddOperation(method, new OpenApiOperation(operation) { OperationId = operation.OperationId + "_" + step });
                document.Paths[path.Replace(StepPart, step, StringComparison.Ordinal)] = own;
            }
        }

        public OpenApiOperation Copy(OpenApiOperation general, string action)
        {
            var own = new OpenApiOperation(general)
            {
                OperationId = key.Replace('.', '_') + "_" + action,
                Tags = new HashSet<OpenApiTagReference> { new(module) },
                Parameters = general.Parameters?.Where(p => p.Name is not ("module" or "model" or "step")).ToList(),
            };
            var responses = own.Responses = new OpenApiResponses();
            foreach (var (status, response) in general.Responses ?? [])
                responses[status] = status is "200" or "201" && action != nameof(ModelApiController.Export)
                    ? new OpenApiResponse { Description = response.Description, Content = Of(Json, action == nameof(ModelApiController.List) ? Page() : row) }
                    : response;
            if (action is nameof(ModelApiController.Create) or nameof(ModelApiController.Replace)) own.RequestBody = Body(Json);
            if (action == nameof(ModelApiController.Patch)) own.RequestBody = Body("application/merge-patch+json");
            return own;
        }

        private OpenApiRequestBody Body(string type) => new() { Required = true, Content = Of(type, row) };

        private static Dictionary<string, OpenApiMediaType> Of(string type, IOpenApiSchema schema) => new() { [type] = new OpenApiMediaType { Schema = schema } };

        private OpenApiSchema Page() => new()
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["items"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = row },
                ["page"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["pageSize"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["total"] = new OpenApiSchema { Type = JsonSchemaType.Integer },
                ["limit"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Description = "In place of page, pageSize and total in a list by cursor." },
                ["next"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Description = "The cursor of the next rows." },
            },
        };
    }

    /// <summary>The row of a model: its names with their types; one no save writes is read-only.</summary>
    private static async Task<OpenApiSchema> SchemaAsync(ModelApi api, RecordModel type, ApiListNames names, CancellationToken ct)
    {
        var saves = new[] { await api.SaveAsync(type.Key, create: true, ct), await api.SaveAsync(type.Key, create: false, ct) };
        var written = saves.SelectMany(s => s?.Map?.Keys ?? []).ToHashSet(StringComparer.Ordinal);
        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object, Title = type.Title?.Resolve(CultureInfo.CurrentUICulture),
            Properties = new Dictionary<string, IOpenApiSchema>(),
        };
        foreach (var name in (names.Fields ?? written).Union(written, StringComparer.Ordinal))
        {
            var field = RecordFields.Of(type, name);
            var own = field is null ? new OpenApiSchema() : Value(field);
            own.ReadOnly = !written.Contains(name);
            schema.Properties[name] = own;
        }
        schema.Properties[ModelApi.AllowedActions] = new OpenApiSchema
            { Type = JsonSchemaType.Array, ReadOnly = true, Items = new OpenApiSchema { Type = JsonSchemaType.String } };
        return schema;
    }

    private static OpenApiSchema Value(RecordField field)
    {
        var type = field.Type switch
        {
            "number" or "lookup" => JsonSchemaType.Integer,
            "decimal" => JsonSchemaType.Number,
            "bool" => JsonSchemaType.Boolean,
            _ => JsonSchemaType.String,
        };
        return new OpenApiSchema
        {
            Type = field.Required ? type : type | JsonSchemaType.Null,
            Title = field.Named(ModelApi.Culture),
            Format = field.Type is "date" or "datetime" ? "date-time" : null,
            MaxLength = field.IsText ? field.MaxLength : null,
            Enum = field is { OnlyChoices: true, Required: true, Choices: { Count: > 0 } choices } ? choices.Select(c => (JsonNode)JsonValue.Create(c.Value)!).ToList() : null,
        };
    }
}

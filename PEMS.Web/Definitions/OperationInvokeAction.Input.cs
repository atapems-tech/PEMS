using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The arguments of an operation, read from the request, the user and the uploaded files.</summary>
public sealed partial class OperationInvokeAction
{
    /// <summary>The value of one parameter of the operation, by its type: a file, a list, a plain value, an object built from fields, or a value of the caller;
    /// or the refusal of what was sent.</summary>
    private static async Task<(object? Value, ActionOutcome? Refused)> ArgumentAsync(IServiceProvider services, ParameterInfo p, ActionInvocation invocation,
        Dictionary<string, object?> context, CancellationToken ct)
    {
        var type = p.ParameterType;
        var args = invocation.Parameters?["args"] as JsonObject;
        var arg = args?[p.Name!];
        if (type == typeof(CancellationToken)) return (ct, null);
        if (IsFile(type)) return await FilesAsync(services, p, Str(arg), invocation, ct);
        if (IsIdList(type)) return Ids(p, Str(arg), invocation);
        if (IsTextList(type)) return IsRoles(p) ? (invocation.Roles.ToList(), null) : Texts(p, Str(arg), invocation);
        if (OperationReader.IsSimple(type)) return Plain(type, p.Name!, Str(arg) ?? "field:" + p.Name, p.HasDefaultValue, invocation, context);
        if (IsInput(type)) return Input(type, arg as JsonObject ?? [], invocation, context);
        if (IsBag(type))
        {
            // only built when the definition names it: an optional options object stays null otherwise
            var named = args?.ContainsKey(p.Name!) == true;
            return named ? Bag(type, arg as JsonObject ?? [], invocation, context) : (p.HasDefaultValue ? p.DefaultValue : null, null);
        }
        var ctor = Widest(type);
        var given = ctor.GetParameters()
            .Select(cp => context[cp.Name!] is List<string> roles && cp.ParameterType != typeof(List<string>) ? roles.AsReadOnly() : context[cp.Name!]);
        return (ctor.Invoke(given.ToArray()), null);
    }

    /// <summary>A file is a byte[] (required, the file of the field), an <see cref="OperationFile"/> (optional: null when none is chosen) or a list of them
    /// (every file of the field, none is an empty list); source "file:&lt;field&gt;", else the parameter name .</summary>
    private static async Task<(object? Value, ActionOutcome? Refused)> FilesAsync(IServiceProvider services, ParameterInfo p, string? source,
        ActionInvocation invocation, CancellationToken ct)
    {
        var (type, fileField) = (p.ParameterType, source?.StartsWith("file:") == true ? source[5..] : p.Name!);
        var chosen = (invocation.Files ?? []).Where(f => f.Field == fileField && f.Length > 0).ToList();
        if (type == typeof(byte[]) && chosen.Count == 0)
            return (null, ActionOutcome.Refused(fileField, TranslatableText.Of(("en", "Choose a file."), ("fa", "یک فایل انتخاب کنید."))));
        if (chosen.Count == 0) return (type == typeof(OperationFile) ? null : new List<OperationFile>(), null);
        var upload = invocation.Parameters?["upload"] as JsonObject;
        var uploadGuard = services.GetService<IUploadGuard>();
        if (uploadGuard is null || upload is null || !UploadProfiles.TryGetValue(Str(upload["profile"]) ?? "", out var profile))
            return (null, ActionOutcome.NotSetUp);
        var limitMb = WholeNumber(upload["maxFileMb"]) ?? 0;
        var read = new List<OperationFile>();
        foreach (var file in type == typeof(OperationFile) || type == typeof(byte[]) ? chosen.Take(1) : chosen)
        {
            if (limitMb > 0 && file.Length > limitMb * 1024L * 1024L)
                return (null, ActionOutcome.Refused(fileField,
                    Msg($"File {file.FileName} is larger than {limitMb} MB.", $"حجم فایل {file.FileName} بیش از {limitMb} مگابایت است.")));
            var check = await uploadGuard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
            if (!check.Ok)
                return (null, ActionOutcome.Refused(fileField,
                    Msg($"File {file.FileName} was refused ({check.Error}).", $"فایل {file.FileName} رد شد ({check.Error}).")));
            await using var stream = file.Open();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            read.Add(new OperationFile(file.FileName, file.ContentType, buffer.ToArray()));
        }
        return (type == typeof(byte[]) ? read[0].Bytes : type == typeof(OperationFile) ? read[0] : read, null);
    }

    private static (object? Value, ActionOutcome? Refused) Ids(ParameterInfo p, string? source, ActionInvocation invocation)
    {
        source ??= "field:" + p.Name;
        var text = source.StartsWith("literal:") ? source[8..] : invocation.Values.GetValueOrDefault(source.StartsWith("field:") ? source[6..] : p.Name!);
        var ids = new List<int>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(FormEngine.NormalizeDigits(part), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) ids.Add(id);
            else return (null, NotValid(p.Name));
        return (p.ParameterType == typeof(int[]) ? ids.ToArray() : ids, null);
    }

    /// <summary>The repeated values of the field named by field:name (the same field as the parameter when no source is given); at most
    /// <see cref="MaxTextListItems"/> values of <see cref="MaxTextListLength"/> characters, empty ones dropped.</summary>
    private static (object? Value, ActionOutcome? Refused) Texts(ParameterInfo p, string? source, ActionInvocation invocation)
    {
        var field = source?.StartsWith("field:") == true ? source[6..] : p.Name!;
        var items = (invocation.Values.GetValueOrDefault(field) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        if (items.Count > MaxTextListItems || items.Any(x => x.Length > MaxTextListLength)) return (null, NotValid(p.Name));
        return (p.ParameterType.IsArray ? items.ToArray() : items, null);
    }

    /// <summary>A plain value: refused when it does not fit the type, and when a number or a date is missing that has no default (a missing checkbox is
    /// false).</summary>
    private static (object? Value, ActionOutcome? Refused) Plain(Type type, string name, string source, bool optional, ActionInvocation invocation,
        Dictionary<string, object?> context)
    {
        var text = SourceText(source, invocation.Values, context);
        var converted = EntityJson.Convert(type, text);
        if (converted is EntityJson.NotConvertible) return (null, NotValid(name));
        var needed = type.IsValueType && Nullable.GetUnderlyingType(type) is null && type != typeof(bool);
        return needed && !optional && string.IsNullOrWhiteSpace(text) ? (null, Missing(name)) : (converted, null);
    }

    private static (object? Value, ActionOutcome? Refused) Input(Type type, JsonObject map, ActionInvocation invocation, Dictionary<string, object?> context)
    {
        var ctor = Widest(type);
        var built = new List<object?>();
        foreach (var cp in ctor.GetParameters())
        {
            var source = Str(map.FirstOrDefault(kv => string.Equals(kv.Key, cp.Name, StringComparison.OrdinalIgnoreCase)).Value)
                ?? "field:" + CamelCase(cp.Name!);
            var (value, refused) = Plain(cp.ParameterType, cp.Name!, source, false, invocation, context);
            if (refused is not null) return (null, refused);
            built.Add(value);
        }
        return (ctor.Invoke(built.ToArray()), null);
    }

    private static (object? Value, ActionOutcome? Refused) Bag(Type type, JsonObject map, ActionInvocation invocation, Dictionary<string, object?> context)
    {
        var bag = Activator.CreateInstance(type)!;
        foreach (var property in Settable(type))
        {
            var (value, refused) = Plain(property.PropertyType, property.Name, Str(map[property.Name])
                ?? "field:" + CamelCase(property.Name), true, invocation, context);
            if (refused is not null) return (null, refused);
            property.SetValue(bag, value);
        }
        return (bag, null);
    }
}

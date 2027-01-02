using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PEMS.Licensing.Crypto;

namespace PEMS.Licensing.Formats;

/// <summary>A list that was read, the hash of its content (the same with and without a signature) and the name of the key that signed it.</summary>
public sealed record ReadList(ProductList List, string Hash, string? SignedBy);

/// <summary>Reads and writes the list of a version or package. Signed it is an envelope (<see cref="SignedFile"/>) with the name <see cref="Signed"/>; before
/// that the bare content with the name <see cref="Unsigned"/>, so one is never taken for the other.</summary>
public static partial class ProductListFile
{
    public const int CurrentForm = 2;
    public const string Signed = "pems-list.json", Unsigned = "pems-list.unsigned.json";

    /// <summary>The folder of the files in a zip.</summary>
    public const string FilesFolder = "files/";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static byte[] ToBytes(ProductList list) => JsonSerializer.SerializeToUtf8Bytes(list, Options);

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>Reads a signed list: signed by a key the program trusts, and as a list.</summary>
    public static LicenseResult<ReadList> ReadSigned(string? text, TrustedKeySet keys)
    {
        var opened = keys.Open(text, FileFormats.List);
        if (!opened.Ok) return LicenseResult<ReadList>.Fail(opened.Failure, opened.Detail);
        var (file, key) = opened.Value!;
        var read = Read(file.PayloadBytes, key.KeyId);
        return read.Ok && key.RetiredAfter is { } end && !(read.Value!.List.BuildDate <= DateOnly.FromDateTime(end.UtcDateTime))
            ? LicenseResult<ReadList>.Fail(LicenseFailure.KeyRetired, key.KeyId)
            : read;
    }

    /// <summary>Reads the bare content. It says nothing about where the list comes from.</summary>
    public static LicenseResult<ReadList> ReadUnsigned(byte[] content) => Read(content, null);

    private static LicenseResult<ReadList> Read(byte[] content, string? signedBy)
    {
        ProductList? list;
        try { list = JsonSerializer.Deserialize<ProductList>(content, Options); }
        catch (JsonException e) { return LicenseResult<ReadList>.Fail(LicenseFailure.BadEncoding, e.Path ?? "json"); }
        if (list is null) return LicenseResult<ReadList>.Fail(LicenseFailure.BadEncoding, "json");
        if (list.Form != CurrentForm) return LicenseResult<ReadList>.Fail(LicenseFailure.UnknownVersion, list.Form.ToString());
        return WrongPlace(list) is { } place
            ? LicenseResult<ReadList>.Fail(LicenseFailure.BadEncoding, place)
            : LicenseResult<ReadList>.Success(new ReadList(list, Hash(content), signedBy));
    }

    /// <summary>The first place of a list that cannot be right; null when every place is.</summary>
    private static string? WrongPlace(ProductList list)
    {
        if (!IsVersion(list.Product)) return $"product: {list.Product}";
        if (Gaps(list.Parts) || Gaps(list.Files) || Gaps(list.Migrations) || Gaps(list.Definitions) || Gaps(list.DataSets)) return "null";
        if (list.From is { } from && !IsVersion(from.Product)) return $"from: {from.Product}";
        if (list.OldestOrigin is { } oldest && !IsVersion(oldest)) return $"oldestOrigin: {oldest}";
        if (list.Decisions is { } decisions && (list.Kind != PackageKind.Update || Gaps(decisions) || decisions.DistinctBy(d => d.Place).Count() != decisions.Count
            || decisions.Any(d => d.Choice == ConflictChoice.Edited && !IsJson(d.Content)))) return "decisions";
        var names = new HashSet<(string, string)>();
        if (list.Parts.FirstOrDefault(p => !IsRight(p) || !names.Add((p.Kind, p.Name))) is { } part) return $"parts: {part.Name}";
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // two names that differ only in case are one file on Windows
        var parts = list.Parts.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return list.Files.FirstOrDefault(f => !IsSafePath(f.Path) || !paths.Add(f.Path) || f.Size < 0 || !Sha256Text().IsMatch(f.Sha256 ?? "")
            || f.Part is { } of && !parts.Contains(of)) is { } file ? $"files: {file.Path}" : null;
    }

    private static bool IsJson(string? text)
    {
        try { return text is not null && JsonDocument.Parse(text) is not null; }
        catch (JsonException) { return false; }
    }

    private static bool Gaps<T>(IReadOnlyList<T>? items) where T : class => items is null || items.Any(i => i is null);

    private static bool IsRight(ListPart part) => !string.IsNullOrWhiteSpace(part.Name) && !string.IsNullOrWhiteSpace(part.Kind) && IsVersion(part.Version)
        && (part.Fits is not { } fits || IsVersion(fits.From) && (fits.To is null || IsVersion(fits.To)));

    /// <summary>A version of three numbers without leading zeros.</summary>
    public static bool IsVersion(string? text) => text is not null && VersionText().IsMatch(text);

    /// <summary>A path that stays below its folder on Windows and Linux.</summary>
    public static bool IsSafePath(string? path) => !string.IsNullOrEmpty(path) && !path.Any(c => c is '\\' or ':' || char.IsControl(c))
        && path.Split('/').All(name => name.Length > 0 && name[^1] is not ('.' or ' '));

    [GeneratedRegex(@"^(0|[1-9][0-9]{0,8})(\.(0|[1-9][0-9]{0,8})){2}\z")]
    private static partial Regex VersionText();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Sha256Text();
}

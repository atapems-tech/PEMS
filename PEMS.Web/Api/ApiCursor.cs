using System.Buffers.Binary;
using System.Buffers.Text;

namespace PEMS.Web.Api;

/// <summary>Where a list goes on: after the row <paramref name="Id"/>, in the order of the ids or backwards. The caller gets it as a text without a
/// meaning.</summary>
public readonly record struct ApiCursor(int Id, bool Descending)
{
    private const int Length = sizeof(int) + 1;

    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, Id);
        bytes[^1] = Descending ? (byte)1 : (byte)0;
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>The cursor a text stands for; null when it is none.</summary>
    public static ApiCursor? Read(string text)
    {
        if (!Base64Url.IsValid(text, out var length) || length != Length) return null;
        var bytes = Base64Url.DecodeFromChars(text);
        return new(BinaryPrimitives.ReadInt32BigEndian(bytes), bytes[^1] == 1);
    }
}

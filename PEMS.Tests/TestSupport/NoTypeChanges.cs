using PEMS.Application.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>The field type changes of a test that changes no published type: nothing is counted.</summary>
internal sealed class NoTypeChanges : IFieldTypeChanges
{
    public Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength, string? precision, string? scale, string? target)
        => Task.FromResult<List<FieldTypeChange>>([]);
}

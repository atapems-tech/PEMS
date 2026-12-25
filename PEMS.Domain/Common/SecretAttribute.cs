namespace PEMS.Domain.Common;

/// <summary>
/// SCRUM-1398: marks a property that holds a secret (a password hash, a stamp, a token, a key, a recovery code). No definition reads or writes its column: a model cannot adopt it, and no
/// list, lookup, export, search, total, condition or label reads it. Mark a new secret here; nothing else is needed.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SecretAttribute : Attribute;

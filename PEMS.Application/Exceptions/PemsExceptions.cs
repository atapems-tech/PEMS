namespace PEMS.Application.Exceptions;

/// <summary>The error taxonomy of the application: what went wrong, not how it is shown.</summary>
public enum PemsErrorKind
{
    /// <summary>The record or resource does not exist (or the caller may not know it exists).</summary>
    NotFound,
    /// <summary>The request is fine but the current state refuses it: concurrency, a unique key, a frozen document, a wrong workflow stage.</summary>
    Conflict,
    /// <summary>The input breaks a rule the user can fix.</summary>
    Validation,
    /// <summary>The caller is known and not allowed.</summary>
    Forbidden,
    /// <summary>A dependency is down or too slow (database, storage, mail); trying again later can work.</summary>
    Unavailable,
    Unexpected,
}

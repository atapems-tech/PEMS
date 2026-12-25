namespace PEMS.Application.Exceptions;

/// <summary>
/// The error taxonomy of the application (SCRUM-464): what went wrong, not how it is shown. One mapping table (guideline chapter 08, PemsErrorMapper in PEMS.Web)
/// turns a kind into the HTTP status, the stable code and the localised text; no exception message ever reaches a user.
/// </summary>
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
    /// <summary>Anything else: a defect. Shown generically, logged in full.</summary>
    Unexpected,
}

using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>The duplicate hint of the incoming registration: the letter that already carries the same sender reference.</summary>
public sealed record DccDuplicate(int LetterId, string LetterNumber, string Url);

/// <summary>The next number the registration would take.</summary>
public sealed record DccNumber(string Number);

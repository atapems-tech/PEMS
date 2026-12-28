using System.Globalization;

namespace PEMS.UI.Abstractions;

/// <summary>The language and formatting context a component renders in. Components never look texts up and never format by themselves: they ask this
/// service.</summary>
public interface IPemsLocale
{
    CultureInfo Culture { get; }

    /// <summary>The language used when a text has none for <see cref="Culture"/> (the product default).</summary>
    string DefaultLanguage { get; }

    bool IsRightToLeft { get; }

    /// <summary>Resolves a translatable text for <see cref="Culture"/> (null gives an empty string).</summary>
    string Text(TranslatableText? text);

    /// <summary>The same for what a record holds (its name as a choice, a status): a word that is stored in one language is shown in the reader's when
    /// the host knows it (<see cref="IStoredWords"/>), otherwise as it is stored.</summary>
    string Stored(TranslatableText? text);

    /// <summary>Formats a data value for display: dates (Jalali for Persian), numbers, other values as text. Never translates.</summary>
    string Format(object? value, ValueKind kind = ValueKind.Auto);

    /// <summary>Applies the language's digits to text that is already formatted for display (Persian digits for Persian when enabled, unchanged otherwise). For
    /// counts and page numbers that must keep their plain format; never use it on URLs, ids or values that are posted back.</summary>
    string Digits(string text);
}

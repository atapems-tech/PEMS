---
name: pems-localization
description: Add or change a user-visible text in PEMS (texts of definitions in fa and en, platform resource keys, scripts) without failing the key coverage test.
---

# PEMS localization (guideline 02; tests: `LocalizationKeyCoverageTests`, `ShellAccessibilityTests`)

1. **A text of a module stands in its definition**, in both languages: `{ "fa": "...", "en": "..." }`. No resource key, no C#. The loader refuses a definition with one language missing.
2. **A text of an engine** is a `TranslatableText.Of(("en", ...), ("fa", ...))` beside its use; the G3 check refuses Persian-only literals.
3. **Only the texts of the shell and the accepted pages** are resource keys, in both `PEMS.Web/Resources/SharedResource.resx` and `SharedResource.fa.resx` (keep BOM and CRLF). A key without a Persian entry fails `LocalizationKeyCoverageTests`; a dynamic key (`Localizer["Prefix_" + x]`) is not checked, so add every key it can produce. Remove a key with its last use.
4. Persian is real Persian, not a copy. Scripts take texts from `data-*` attributes, never literals.
5. Direction: logical CSS properties; `dir="ltr"` only for codes, numbers and references. The browser check of both languages is a QA line.

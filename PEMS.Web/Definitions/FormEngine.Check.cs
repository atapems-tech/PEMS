using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Validation;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

public static partial class FormEngine
{
    /// <summary>One run of <see cref="CheckDefinition"/>: a method for each part of a form, in the order the errors are listed.</summary>
    private sealed class DefinitionCheck(FormDefinition form)
    {
        private readonly List<DefinitionFieldError> errors = [];
        private readonly HashSet<string> names = form.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        private readonly HashSet<string> regions = new(StringComparer.Ordinal);

        public IReadOnlyList<DefinitionFieldError> Run()
        {
            if (form.Columns is < 1 or > 2) errors.Add(new("/columns", "range", "Def_Err_Range", "columns is 1 or 2."));
            Layout();
            Text(form.SubmitConfirm, "/submitConfirm");
            AutoSave();
            Links();
            for (var i = 0; i < form.Fields.Count; i++) Field(form.Fields[i], $"/fields/{i}");
            Rules(form.Rules, "/rules");
            Text(form.Title, "/title");
            Text(form.PageTitle, "/pageTitle");
            Text(form.SubmitLabel, "/submitLabel");
            Text(form.CancelLabel, "/cancelLabel");
            if (form.CancelUrl is { } cancel && (!cancel.StartsWith('/') || cancel.StartsWith("//", StringComparison.Ordinal))) errors.Add(new("/cancelUrl", "pattern", "Def_Err_Pattern", "cancelUrl is a local path."));
            Sections();
            Panels();
            SubmitActions();
            return errors;
        }

        private void Layout()
        {
            if (form.Layout is not { } layout) return;
            if (layout.Gap is < 0 or > 5) errors.Add(new("/layout/gap", "range", "Def_Err_Range", "gap is between 0 and 5."));
            if (layout.Breakpoint is not ("sm" or "md" or "lg" or "xl" or "xxl")) errors.Add(new("/layout/breakpoint", "pattern", "Def_Err_Pattern", "breakpoint is sm, md, lg, xl or xxl."));
            var spanTotal = 0;
            foreach (var (region, i) in layout.Regions.Select((x, i) => (x, i)))
            {
                var key = region.Key ?? "";
                if (!Regex.IsMatch(key, "^[a-z][a-z0-9-]{0,40}$")) errors.Add(new($"/layout/regions/{i}/key", "pattern", "Def_Err_Pattern", "A region key uses lowercase letters, digits and hyphens."));
                else if (!regions.Add(key)) errors.Add(new($"/layout/regions/{i}/key", "duplicate", "Def_Err_Duplicate", $"The region '{key}' is used twice."));
                if (region.Span is < 1 or > 12) errors.Add(new($"/layout/regions/{i}/span", "range", "Def_Err_Range", "span is between 1 and 12."));
                else spanTotal += region.Span;
            }
            if (layout.Regions.Count == 0) errors.Add(new("/layout/regions", "required", "Def_Err_Required", "A form layout needs at least one region."));
            if (spanTotal > 12) errors.Add(new("/layout/regions", "range", "Def_Err_Range", "The region spans of one row total at most 12."));
        }

        private void AutoSave()
        {
            if (form.AutoSave is not { } auto) return;
            Text(auto.Saved, "/autoSave/saved"); Text(auto.Failed, "/autoSave/failed");
            if (form.SubmitActions?.Any(a => a.Key == auto.Submit) != true) errors.Add(new("/autoSave/submit", "unknown-field", "Def_Err_UnknownField", $"autoSave.submit names a submit action of the form; '{auto.Submit}' is not one."));
            if (auto.Seconds is < 10 or > 600) errors.Add(new("/autoSave/seconds", "range", "Def_Err_Range", "autoSave.seconds is between 10 and 600."));
            if (auto.Flag is { } flagName && !names.Contains(flagName)) errors.Add(new("/autoSave/flag", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{flagName}'."));
        }

        private void Links()
        {
            for (var i = 0; i < (form.Links?.Count ?? 0); i++)
            {
                var link = form.Links![i];
                Text(link.Label, $"/links/{i}/label");
                Expr(link.Visible, $"/links/{i}/visible");
                if (!LocalHref.IsMatch(link.Href ?? "")) errors.Add(new($"/links/{i}/href", "pattern", "Def_Err_Pattern", "A form link is a local address (/...) and its placeholders are {field}."));
                else foreach (Match m in Placeholder.Matches(link.Href!))
                    if (!names.Contains(m.Groups[1].Value)) errors.Add(new($"/links/{i}/href", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{m.Groups[1].Value}'."));
            }
        }

        private void Field(FieldDescriptor f, string at)
        {
            Text(f.Label, at + "/label");
            Text(f.HelpText, at + "/helpText");
            Text(f.Placeholder, at + "/placeholder");
            Expr(f.Visible, at + "/visible"); Expr(f.RequiredWhen, at + "/requiredWhen"); Expr(f.ReadOnlyWhen, at + "/readOnlyWhen"); Expr(f.SlugFrozenWhen, at + "/slugFrozenWhen");
            Rules(f.Rules, at + "/rules");
            if (f.Rules?.Any(r => !string.IsNullOrEmpty(r.Field)) == true) errors.Add(new(at + "/rules", "field-not-allowed", "Def_Err_Type", "A field rule shows its message on the field itself; 'field' belongs to form rules."));
            foreach (var (k, t) in new (string, TranslatableText?)[] { ("required", f.Messages?.Required), ("maxLength", f.Messages?.MaxLength), ("minLength", f.Messages?.MinLength), ("pattern", f.Messages?.Pattern), ("min", f.Messages?.Min), ("max", f.Messages?.Max), ("invalid", f.Messages?.Invalid), ("notAllowed", f.Messages?.NotAllowed) })
                Text(t, $"{at}/messages/{k}");
            foreach (var (o, j) in (f.Options ?? []).Select((o, j) => (o, j))) Text(o.Label, $"{at}/options/{j}/label");
            if (f.Kind is FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect && (f.Options is null || f.Options.Count == 0) && string.IsNullOrEmpty(f.OptionsFrom) && f.OptionsSource is null && string.IsNullOrEmpty(f.SearchSource))
                errors.Add(new(at + "/options", "required", "Def_Err_Required", "A Select or Radio field needs options, optionsFrom, optionsSource or searchSource."));
            CheckOptionsAsked(f, at, errors);
            // SCRUM-845: a searched multiSelect may name optionsFrom: the known choices that label the chosen values (a prefilled recipient shows its name) and check the post
            if (!string.IsNullOrEmpty(f.SearchSource) && (f.Kind is not (FieldKind.Select or FieldKind.MultiSelect) || (f.Kind == FieldKind.Select && !string.IsNullOrEmpty(f.OptionsFrom)) || f.Options is { Count: > 0 }))
                errors.Add(new(at + "/searchSource", "overlap", "Def_Err_Overlap", "searchSource belongs to a select or multiSelect field and replaces options (a multiSelect may name optionsFrom for the labels of its chosen values)."));
            if (!string.IsNullOrEmpty(f.DependsOn) || !string.IsNullOrEmpty(f.DependsSource) || !string.IsNullOrEmpty(f.DependsArg))
            {
                if (f.Kind != FieldKind.Select || string.IsNullOrEmpty(f.DependsOn) || string.IsNullOrEmpty(f.DependsSource) || string.IsNullOrEmpty(f.DependsArg)) errors.Add(new(at + "/dependsOn", "field-not-allowed", "Def_Err_Type", "dependsOn, dependsSource and dependsArg belong together on a select field."));
                else if (!names.Contains(f.DependsOn) || f.DependsOn == f.Name) errors.Add(new(at + "/dependsOn", "unknown-field", "Def_Err_UnknownField", $"The form has no other field '{f.DependsOn}'."));
            }
            if (f.Ordered && (f.Kind != FieldKind.MultiSelect || !string.IsNullOrEmpty(f.SearchSource)))
                errors.Add(new(at + "/ordered", "field-not-allowed", "Def_Err_Type", "ordered belongs to a multiSelect field with options or optionsFrom."));
            if (!string.IsNullOrEmpty(f.SearchSource) && !Regex.IsMatch(f.SearchSource, "^[A-Za-z][A-Za-z0-9]{0,40}$"))
                errors.Add(new(at + "/searchSource", "pattern", "Def_Err_Pattern", "searchSource is the name of a search type (letters and digits)."));
            if (!string.IsNullOrEmpty(f.UploadUrl) && (f.Kind != FieldKind.RichText || !Regex.IsMatch(f.UploadUrl, "^/a/[a-z0-9][a-z0-9._-]{0,80}$")))
                errors.Add(new(at + "/uploadUrl", "pattern", "Def_Err_Pattern", "uploadUrl belongs to a richText field and is the address of an action: /a/{key}."));
            if (!string.IsNullOrEmpty(f.OptionsFrom) && f.Options is { Count: > 0 }) errors.Add(new(at + "/optionsFrom", "overlap", "Def_Err_Overlap", "A field takes its options from one place: options or optionsFrom, not both."));
            if (f.OptionsSource is not null)
            {
                if (f.Kind is not (FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect) || !string.IsNullOrEmpty(f.OptionsFrom) || f.Options is { Count: > 0 } || !string.IsNullOrEmpty(f.SearchSource))
                    errors.Add(new(at + "/optionsSource", "overlap", "Def_Err_Overlap", "optionsSource belongs to a select, radio or multiSelect field and replaces options and optionsFrom."));
                else if (f.OptionsSource["kind"]?.ToString() is not ("provider" or "static"))
                    errors.Add(new(at + "/optionsSource/kind", "pattern", "Def_Err_Pattern", "optionsSource is the payload of a data source: kind provider or static."));
            }
            if (f.MergeFields is { Count: > 0 })
            {
                if (f.Kind != FieldKind.RichText) errors.Add(new(at + "/mergeFields", "field-not-allowed", "Def_Err_Type", "mergeFields belong to a richText field."));
                foreach (var (m, j) in f.MergeFields.Select((m, j) => (m, j))) { Text(m.Label, $"{at}/mergeFields/{j}/label"); if (!Regex.IsMatch(m.Value ?? "", "^[A-Za-z][A-Za-z0-9_.]*$")) errors.Add(new($"{at}/mergeFields/{j}/value", "pattern", "Def_Err_Pattern", "A merge field name is a letter followed by letters, digits, dots or underscores.")); }
            }
            if (f.Span is { } span && (span < 1 || span > Math.Max(form.Columns, 1))) errors.Add(new(at + "/span", "range", "Def_Err_Range", "span is between 1 and the form's columns."));
            if (!string.IsNullOrEmpty(f.Pattern))
            {
                try { _ = new Regex(f.Pattern, RegexOptions.CultureInvariant, PatternTimeout); }
                catch (ArgumentException) { errors.Add(new(at + "/pattern", "invalid-pattern", "Def_Err_Pattern", "The pattern is not a regular expression.")); }
            }
            if (f.Min is { } lo && f.Max is { } hi && lo > hi) errors.Add(new(at + "/min", "range", "Def_Err_Range", "min is larger than max."));
            if (f.ItemRows is { } itemRows) ItemRows(f, itemRows, at + "/itemRows");
            if (f.Suggest is { } suggest) Suggest(f, suggest, at + "/suggest");
            if (f.Check is { } check) Check(f, check, at + "/check");
            if (f.Reload && (f.Kind != FieldKind.Select || !string.IsNullOrEmpty(f.DependsOn) || f.Hidden)) errors.Add(new(at + "/reload", "field-not-allowed", "Def_Err_Type", "reload belongs to a shown select field without dependsOn."));
        }

        private void Sections()
        {
            var sectioned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (section, i) in (form.Sections ?? []).Select((x, i) => (x, i)))
            {
                Text(section.Title, $"/sections/{i}/title"); Text(section.Description, $"/sections/{i}/description");
                if (!Regex.IsMatch(section.Key ?? "", "^[a-z][a-z0-9-]{0,40}$")) errors.Add(new($"/sections/{i}/key", "pattern", "Def_Err_Pattern", "A section key uses lowercase letters, digits and hyphens."));
                if (section.Columns is < 1 or > 2) errors.Add(new($"/sections/{i}/columns", "range", "Def_Err_Range", "columns is 1 or 2."));
                if (form.Layout is null && section.Region is not null) errors.Add(new($"/sections/{i}/region", "overlap", "Def_Err_Overlap", "region needs a form layout."));
                if (form.Layout is not null && (string.IsNullOrWhiteSpace(section.Region) || !regions.Contains(section.Region))) errors.Add(new($"/sections/{i}/region", "unknown-region", "Def_Err_UnknownField", $"The form layout has no region '{section.Region}'."));
                foreach (var field in section.Fields)
                    if (!names.Contains(field)) errors.Add(new($"/sections/{i}/fields", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{field}'."));
                    else if (!sectioned.Add(field)) errors.Add(new($"/sections/{i}/fields", "duplicate", "Def_Err_FormFieldDuplicate", $"The field '{field}' occurs in more than one section."));
            }
        }

        // SCRUM-995: the side panel and save-and-next
        private void Panels()
        {
            var panelKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (panel, i) in (form.Panels ?? []).Select((x, i) => (x, i)))
            {
                var at = $"/panels/{i}";
                Text(panel.Title, at + "/title"); Text(panel.Empty, at + "/empty");
                if (!PanelKey.IsMatch(panel.Key ?? "")) errors.Add(new(at + "/key", "pattern", "Def_Err_Pattern", "A panel key uses lowercase letters, digits and hyphens."));
                else if (!panelKeys.Add(panel.Key)) errors.Add(new(at + "/key", "duplicate", "Def_Err_FormFieldDuplicate", $"The panel key '{panel.Key}' is used twice."));
                var bound = form.Fields.FirstOrDefault(f => f.Name == panel.Field);
                if (bound is null) errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{panel.Field}'."));
                if (panel.Kind == "files")
                {
                    if (bound is not null && bound.Kind != FieldKind.File) errors.Add(new(at + "/field", "field-not-allowed", "Def_Err_Type", "A files panel shows the files of a file field."));
                    if (panel.Source is not null || panel.LabelField is not null || panel.SubField is not null || panel.Href is not null) errors.Add(new(at + "/source", "field-not-allowed", "Def_Err_Type", "source, labelField, subField and href belong to a rows panel."));
                }
                else if (panel.Kind == "rows")
                {
                    if (!PanelSource.IsMatch(panel.Source ?? "")) errors.Add(new(at + "/source", "pattern", "Def_Err_Pattern", "A rows panel reads a data source of this host: /d/{key} with its query; {value} takes the field's value."));
                    if (!ItemName.IsMatch(panel.LabelField ?? "")) errors.Add(new(at + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of a row (letters and digits)."));
                    if (panel.SubField is not null && !ItemName.IsMatch(panel.SubField)) errors.Add(new(at + "/subField", "pattern", "Def_Err_Pattern", "subField names a value of a row (letters and digits)."));
                    if (panel.Href is not null && !LocalHref.IsMatch(panel.Href)) errors.Add(new(at + "/href", "pattern", "Def_Err_Pattern", "A row link is a local address (/...) and its placeholders are {name} of a value of the row."));
                }
                else errors.Add(new(at + "/kind", "pattern", "Def_Err_Pattern", "A panel kind is files or rows."));
            }
            if (form.PanelsRegion is { } panelsRegion && (form.Layout is null || !regions.Contains(panelsRegion))) errors.Add(new("/panelsRegion", "unknown-region", "Def_Err_UnknownField", $"The form layout has no region '{panelsRegion}'."));
            if (form.PanelsRegion is not null && form.Panels is not { Count: > 0 }) errors.Add(new("/panelsRegion", "overlap", "Def_Err_Overlap", "panelsRegion needs panels."));
        }

        private void SubmitActions()
        {
            foreach (var (submit, i) in (form.SubmitActions ?? []).Select((x, i) => (x, i)))
            {
                if (submit.Keep is { Count: > 0 } && !submit.Next) errors.Add(new($"/submitActions/{i}/keep", "overlap", "Def_Err_Overlap", "keep belongs to a submit action with next."));
                foreach (var kept in submit.Keep ?? [])
                    if (!names.Contains(kept)) errors.Add(new($"/submitActions/{i}/keep", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{kept}'."));
                    else if (form.Fields.First(f => f.Name == kept).Kind == FieldKind.File) errors.Add(new($"/submitActions/{i}/keep", "field-not-allowed", "Def_Err_Type", "A chosen file cannot be kept for the next form."));
            }
        }

        private void Expr(string? source, string at)
        {
            if (string.IsNullOrWhiteSpace(source)) return;
            if (!ExpressionCompiler.TryCompile(source, out var compiled, out var ex, ExpressionRoots)) { errors.Add(new(at, ex!.Code, "Def_Err_Expression", ex.Message)); return; }
        }

        private void Text(TranslatableText? text, string at)
        {
            if (text is null) return;
            if (text.MissingLanguages(["fa", "en"]).Count > 0) errors.Add(new(at, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
        }

        private void Rules(IReadOnlyList<FieldRule>? rules, string at)
        {
            for (var i = 0; i < (rules?.Count ?? 0); i++)
            {
                Expr(rules![i].Expression, $"{at}/{i}/expression");
                Text(rules[i].Message, $"{at}/{i}/message");
                if (rules[i].Field is { } rf && !names.Contains(rf)) errors.Add(new($"{at}/{i}/field", "unknown-field", "Def_Err_UnknownField", $"The form has no field '{rf}'."));
            }
        }

        // SCRUM-947: the source of a suggestion or a check is a data source of this host whose placeholders are {value} and fields of the form
        private void WatchSource(string? source, string at)
        {
            if (!PanelSource.IsMatch(source ?? "")) { errors.Add(new(at, "pattern", "Def_Err_Pattern", "A suggestion or check reads a data source of this host: /d/{key} with its query; {value} takes the field's value, {name} another field.")); return; }
            foreach (Match m in Placeholder.Matches(source!))
                if (m.Groups[1].Value != "value" && !names.Contains(m.Groups[1].Value)) errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", $"The source names '{{{m.Groups[1].Value}}}', which is not a field of the form."));
        }

        private void Suggest(FieldDescriptor f, FieldSuggest suggest, string at)
        {
            var onFirstLine = f.Kind == FieldKind.TextArea && suggest.FirstLine && f.ItemRows is null;   // R4: the first line of a plain text area
            if ((f.Kind != FieldKind.Text && !onFirstLine) || f.Hidden) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "suggest belongs to a shown text field, or to a text area (without item rows) with firstLine."));
            WatchSource(suggest.Source, at + "/source");
            if (suggest.Fill is not { Count: > 0 }) errors.Add(new(at + "/fill", "required", "Def_Err_Required", "suggest fills at least one field."));
            foreach (var (target, itemValue) in suggest.Fill ?? new Dictionary<string, string>())
                if (!names.Contains(target) || target == f.Name || !ItemName.IsMatch(itemValue ?? "")) errors.Add(new(at + "/fill", "unknown-field", "Def_Err_UnknownField", $"fill maps another field of the form ('{target}') to a value of the item."));
            if (suggest.LabelField is not null && !ItemName.IsMatch(suggest.LabelField)) errors.Add(new(at + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of an item (letters and digits)."));
            Text(suggest.Ambiguous, at + "/ambiguous");
        }

        private void Check(FieldDescriptor f, FieldCheck check, string at)
        {
            if (f.Hidden || f.Kind is not (FieldKind.Text or FieldKind.Number or FieldKind.Money or FieldKind.Date or FieldKind.Time or FieldKind.DateTime or FieldKind.Select)) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "check belongs to a shown text, number, date or select field."));
            WatchSource(check.Source, at + "/source");
            foreach (var (column, j) in (check.Columns ?? []).Select((x, j) => (x, j)))
                if (!ItemName.IsMatch(column ?? "")) errors.Add(new($"{at}/columns/{j}", "pattern", "Def_Err_Pattern", "A column names a value of an item (letters and digits)."));
            if (check.ToneField is not null && !ItemName.IsMatch(check.ToneField)) errors.Add(new(at + "/toneField", "pattern", "Def_Err_Pattern", "toneField names a value of an item (letters and digits)."));
            if (check.Tones is not null && (check.ToneField is null || check.Tones.Values.Any(t => t is not ("success" or "danger" or "warning" or "info"))))
                errors.Add(new(at + "/tones", "pattern", "Def_Err_Pattern", "tones map values of toneField to success, danger, warning or info."));
            Text(check.Found, at + "/found"); Text(check.Empty, at + "/empty");
        }

        // SCRUM-996: the columns of an item-rows textarea
        private void ItemRows(FieldDescriptor f, FieldItemRows rows, string at)
        {
            if (f.Kind != FieldKind.TextArea) errors.Add(new(at, "field-not-allowed", "Def_Err_Type", "itemRows belongs to a textArea field."));
            if (rows.Columns is not { Count: > 0 and <= 8 }) errors.Add(new(at + "/columns", "range", "Def_Err_Range", "itemRows has 1 to 8 columns."));
            Text(rows.Add, at + "/add"); Text(rows.Remove, at + "/remove"); Text(rows.NotCatalogued, at + "/notCatalogued");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (column, j) in (rows.Columns ?? []).Select((x, j) => (x, j)))
            {
                var c = $"{at}/columns/{j}";
                Text(column.Label, c + "/label");
                if (!ItemColumnKey.IsMatch(column.Key ?? "")) errors.Add(new(c + "/key", "pattern", "Def_Err_Pattern", "A column key is a lowercase letter followed by letters and digits."));
                else if (!keys.Add(column.Key)) errors.Add(new(c + "/key", "duplicate", "Def_Err_FormFieldDuplicate", $"The column key '{column.Key}' is used twice."));
                if (column.Kind is not ("text" or "number" or "lookup" or "select")) errors.Add(new(c + "/kind", "pattern", "Def_Err_Pattern", "A column kind is text, number, lookup or select."));
                var lookup = column.Kind == "lookup";
                if (lookup && column.Source?.Contains("{q}", StringComparison.Ordinal) != true) errors.Add(new(c + "/source", "pattern", "Def_Err_Pattern", "A lookup column reads a data source of this host: /d/{key} with its query; {q} takes the typed text."));
                var read = lookup || column.Kind == "select" && column.Source is not null;   // SCRUM-1419: a select column has its options, or reads them from a source
                if (column.Kind == "select" && (column.Source is null) == (column.Options is not { Count: > 0 })) errors.Add(new(c + "/options", "required", "Def_Err_Required", "A select column has either options or a source."));
                if (column.Kind != "select" && column.Options is not null) errors.Add(new(c + "/options", "field-not-allowed", "Def_Err_Type", "options belong to a select column."));
                foreach (var (option, k) in (column.Options ?? []).Select((x, k) => (x, k))) Text(option.Label, $"{c}/options/{k}/label");
                if (read && !PanelSource.IsMatch(column.Source ?? "")) errors.Add(new(c + "/source", "pattern", "Def_Err_Pattern", "A column reads a data source of this host: /d/{key} with its query."));
                if (read && !ItemName.IsMatch(column.ValueField ?? "")) errors.Add(new(c + "/valueField", "pattern", "Def_Err_Pattern", "valueField names a value of an item (letters and digits)."));
                if (read && column.LabelField is not null && !ItemName.IsMatch(column.LabelField)) errors.Add(new(c + "/labelField", "pattern", "Def_Err_Pattern", "labelField names a value of an item (letters and digits)."));
                if (!read && (column.Source is not null || column.ValueField is not null || column.LabelField is not null) || !lookup && column.Fill is not null) errors.Add(new(c + "/source", "field-not-allowed", "Def_Err_Type", "source, valueField and labelField belong to a lookup or select column, fill to a lookup column."));
            }
            foreach (var (column, j) in (rows.Columns ?? []).Select((x, j) => (x, j)))
                foreach (var (target, itemValue) in column.Fill ?? new Dictionary<string, string>())
                    if (!keys.Contains(target) || target == column.Key || !ItemName.IsMatch(itemValue ?? "")) errors.Add(new($"{at}/columns/{j}/fill", "unknown-field", "Def_Err_UnknownField", $"fill maps another column of the field ('{target}') to a value of the item."));
        }
    }
}

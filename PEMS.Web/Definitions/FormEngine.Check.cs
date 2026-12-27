using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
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
            if (form.Columns is < 1 or > 2) errors.OutOfRange("/columns", "columns is 1 or 2.");
            Layout();
            Text(form.SubmitConfirm, "/submitConfirm");
            AutoSave();
            Links();
            foreach (var (field, at) in Each(form.Fields, "/fields")) Field(field, at);
            Rules(form.Rules, "/rules");
            Text(form.Title, "/title");
            Text(form.PageTitle, "/pageTitle");
            Text(form.SubmitLabel, "/submitLabel");
            Text(form.CancelLabel, "/cancelLabel");
            if (form.CancelUrl is { } cancel && (!cancel.StartsWith('/') || cancel.StartsWith("//", StringComparison.Ordinal)))
                errors.WrongPattern("/cancelUrl", "cancelUrl is a local path.");
            Sections();
            Panels();
            SubmitActions();
            return errors;
        }

        // ---- the rules the parts share ----

        /// <summary>The items of a list, each with its place in the definition.</summary>
        private static IEnumerable<(T Item, string At)> Each<T>(IEnumerable<T>? items, string at) => (items ?? []).Select((item, i) => (item, $"{at}/{i}"));

        private void Expr(string? source, string at)
        {
            if (!string.IsNullOrWhiteSpace(source)) errors.CheckExpression(source, ExpressionRoots, at);
        }

        private void Text(TranslatableText? text, string at)
        {
            if (text is not null && text.MissingLanguages(["fa", "en"]).Count > 0)
                errors.Add(new(at, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
        }

        /// <summary>The name of a field of this form.</summary>
        private void Known(string name, string at)
        {
            if (!names.Contains(name)) errors.UnknownField(at, $"The form has no field '{name}'.");
        }

        /// <summary>The name of a value of an item or a row; a name that may be left out is not checked when it is.</summary>
        private void ItemValue(string? name, string at, string of, bool optional = true)
        {
            if (name is null && optional || ItemName.IsMatch(name ?? "")) return;
            errors.WrongPattern(at, $"{at[(at.LastIndexOf('/') + 1)..]} names a value of {of} (letters and digits).");
        }

        private void Region(string? region, string at)
        {
            if (form.Layout is null || string.IsNullOrWhiteSpace(region) || !regions.Contains(region))
                errors.Add(new(at, "unknown-region", "Def_Err_UnknownField", $"The form layout has no region '{region}'."));
        }

        private void Rules(IReadOnlyList<FieldRule>? rules, string where)
        {
            foreach (var (rule, at) in Each(rules, where))
            {
                Expr(rule.Expression, at + "/expression");
                Text(rule.Message, at + "/message");
                if (rule.Field is { } field) Known(field, at + "/field");
            }
        }

        // ---- the form ----

        private void Layout()
        {
            if (form.Layout is not { } layout) return;
            if (layout.Gap is < 0 or > 5) errors.OutOfRange("/layout/gap", "gap is between 0 and 5.");
            if (layout.Breakpoint is not ("sm" or "md" or "lg" or "xl" or "xxl"))
                errors.WrongPattern("/layout/breakpoint", "breakpoint is sm, md, lg, xl or xxl.");
            var spanTotal = 0;
            foreach (var (region, at) in Each(layout.Regions, "/layout/regions"))
            {
                var key = region.Key ?? "";
                if (!PanelKey.IsMatch(key)) errors.WrongPattern(at + "/key", "A region key uses lowercase letters, digits and hyphens.");
                else if (!regions.Add(key)) errors.Duplicate(at + "/key", $"The region '{key}' is used twice.");
                if (region.Span is < 1 or > 12) errors.OutOfRange(at + "/span", "span is between 1 and 12.");
                else spanTotal += region.Span;
            }
            if (layout.Regions.Count == 0) errors.Required("/layout/regions", "A form layout needs at least one region.");
            if (spanTotal > 12) errors.OutOfRange("/layout/regions", "The region spans of one row total at most 12.");
        }

        private void AutoSave()
        {
            if (form.AutoSave is not { } auto) return;
            Text(auto.Saved, "/autoSave/saved");
            Text(auto.Failed, "/autoSave/failed");
            if (form.SubmitActions?.Any(a => a.Key == auto.Submit) != true)
                errors.UnknownField("/autoSave/submit", $"autoSave.submit names a submit action of the form; '{auto.Submit}' is not one.");
            if (auto.Seconds is < 10 or > 600) errors.OutOfRange("/autoSave/seconds", "autoSave.seconds is between 10 and 600.");
            if (auto.Flag is { } flag) Known(flag, "/autoSave/flag");
        }

        private void Links()
        {
            foreach (var (link, at) in Each(form.Links, "/links"))
            {
                Text(link.Label, at + "/label");
                Expr(link.Visible, at + "/visible");
                if (!LocalHref.IsMatch(link.Href ?? ""))
                    errors.WrongPattern(at + "/href", "A form link is a local address (/...) and its placeholders are {field}.");
                else foreach (Match m in Placeholder.Matches(link.Href!)) Known(m.Groups[1].Value, at + "/href");
            }
        }

        private void Sections()
        {
            var sectioned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (section, at) in Each(form.Sections, "/sections"))
            {
                Text(section.Title, at + "/title");
                Text(section.Description, at + "/description");
                if (!PanelKey.IsMatch(section.Key ?? "")) errors.WrongPattern(at + "/key", "A section key uses lowercase letters, digits and hyphens.");
                if (section.Columns is < 1 or > 2) errors.OutOfRange(at + "/columns", "columns is 1 or 2.");
                if (form.Layout is not null) Region(section.Region, at + "/region");
                else if (section.Region is not null) errors.Overlap(at + "/region", "region needs a form layout.");
                foreach (var field in section.Fields)
                {
                    Known(field, at + "/fields");
                    if (names.Contains(field) && !sectioned.Add(field))
                        errors.Duplicate(at + "/fields", $"The field '{field}' occurs in more than one section.", "Def_Err_FormFieldDuplicate");
                }
            }
        }

        // the side panel and save-and-next
        private void Panels()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (panel, at) in Each(form.Panels, "/panels"))
            {
                Text(panel.Title, at + "/title");
                Text(panel.Empty, at + "/empty");
                if (!PanelKey.IsMatch(panel.Key ?? "")) errors.WrongPattern(at + "/key", "A panel key uses lowercase letters, digits and hyphens.");
                else if (!keys.Add(panel.Key)) errors.Duplicate(at + "/key", $"The panel key '{panel.Key}' is used twice.", "Def_Err_FormFieldDuplicate");
                var bound = form.Fields.FirstOrDefault(f => f.Name == panel.Field);
                if (bound is null) errors.UnknownField(at + "/field", $"The form has no field '{panel.Field}'.");
                if (panel.Kind == "files")
                {
                    if (bound is not null && bound.Kind != FieldKind.File) errors.Misplaced(at + "/field", "A files panel shows the files of a file field.");
                    if (panel.Source is not null || panel.LabelField is not null || panel.SubField is not null || panel.Href is not null)
                        errors.Misplaced(at + "/source", "source, labelField, subField and href belong to a rows panel.");
                }
                else if (panel.Kind == "rows")
                {
                    if (!PanelSource.IsMatch(panel.Source ?? ""))
                        errors.WrongPattern(at + "/source",
                            "A rows panel reads a data source of this host: /d/{key} with its query; {value} takes the field's value.");
                    ItemValue(panel.LabelField, at + "/labelField", "a row", optional: false);
                    ItemValue(panel.SubField, at + "/subField", "a row");
                    if (panel.Href is not null && !LocalHref.IsMatch(panel.Href))
                        errors.WrongPattern(at + "/href", "A row link is a local address (/...) and its placeholders are {name} of a value of the row.");
                }
                else errors.WrongPattern(at + "/kind", "A panel kind is files or rows.");
            }
            if (form.PanelsRegion is null) return;
            Region(form.PanelsRegion, "/panelsRegion");
            if (form.Panels is not { Count: > 0 }) errors.Overlap("/panelsRegion", "panelsRegion needs panels.");
        }

        private void SubmitActions()
        {
            foreach (var (submit, at) in Each(form.SubmitActions, "/submitActions"))
            {
                if (submit.Keep is { Count: > 0 } && !submit.Next) errors.Overlap(at + "/keep", "keep belongs to a submit action with next.");
                foreach (var kept in submit.Keep ?? [])
                {
                    Known(kept, at + "/keep");
                    if (form.Fields.FirstOrDefault(f => f.Name == kept)?.Kind == FieldKind.File)
                        errors.Misplaced(at + "/keep", "A chosen file cannot be kept for the next form.");
                }
            }
        }

        // ---- one field ----

        private void Field(FieldDescriptor f, string at)
        {
            Text(f.Label, at + "/label");
            Text(f.HelpText, at + "/helpText");
            Text(f.Placeholder, at + "/placeholder");
            Expr(f.Visible, at + "/visible");
            Expr(f.RequiredWhen, at + "/requiredWhen");
            Expr(f.ReadOnlyWhen, at + "/readOnlyWhen");
            Expr(f.SlugFrozenWhen, at + "/slugFrozenWhen");
            Rules(f.Rules, at + "/rules");
            if (f.Rules?.Any(r => !string.IsNullOrEmpty(r.Field)) == true)
                errors.Misplaced(at + "/rules", "A field rule shows its message on the field itself; 'field' belongs to form rules.");
            Messages(f, at + "/messages");
            foreach (var (option, place) in Each(f.Options, at + "/options")) Text(option.Label, place + "/label");
            Choices(f, at);
            if (!string.IsNullOrEmpty(f.UploadUrl) && (f.Kind != FieldKind.RichText || !Regex.IsMatch(f.UploadUrl, "^/a/[a-z0-9][a-z0-9._-]{0,80}$")))
                errors.WrongPattern(at + "/uploadUrl", "uploadUrl belongs to a richText field and is the address of an action: /a/{key}.");
            ChoicesFromOnePlace(f, at);
            MergeFields(f, at + "/mergeFields");
            if (f.Span is { } span && (span < 1 || span > Math.Max(form.Columns, 1)))
                errors.OutOfRange(at + "/span", "span is between 1 and the form's columns.");
            if (!string.IsNullOrEmpty(f.Pattern))
            {
                try { _ = new Regex(f.Pattern, RegexOptions.CultureInvariant, PatternTimeout); }
                catch (ArgumentException) { errors.Add(new(at + "/pattern", "invalid-pattern", "Def_Err_Pattern", "The pattern is not a regular expression."));
                    }
            }
            if (f.Min is { } lo && f.Max is { } hi && lo > hi) errors.OutOfRange(at + "/min", "min is larger than max.");
            if (f.ItemRows is { } itemRows) ItemRows(f, itemRows, at + "/itemRows");
            if (f.Suggest is { } suggest) Suggest(f, suggest, at + "/suggest");
            if (f.Check is { } check) Check(f, check, at + "/check");
            if (f.Reload && (f.Kind != FieldKind.Select || !string.IsNullOrEmpty(f.DependsOn) || f.Hidden))
                errors.Misplaced(at + "/reload", "reload belongs to a shown select field without dependsOn.");
        }

        private void Messages(FieldDescriptor f, string at)
        {
            if (f.Messages is not { } messages) return;
            Text(messages.Required, at + "/required");
            Text(messages.MaxLength, at + "/maxLength");
            Text(messages.MinLength, at + "/minLength");
            Text(messages.Pattern, at + "/pattern");
            Text(messages.Min, at + "/min");
            Text(messages.Max, at + "/max");
            Text(messages.Invalid, at + "/invalid");
            Text(messages.NotAllowed, at + "/notAllowed");
        }

        /// <summary>Where the choices of a field come from, and what belongs only to a field with choices.</summary>
        private void Choices(FieldDescriptor f, string at)
        {
            var (listed, named, searched) = (f.Options is { Count: > 0 }, !string.IsNullOrEmpty(f.OptionsFrom), !string.IsNullOrEmpty(f.SearchSource));
            if (f.Kind is FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect && !listed && !named && f.OptionsSource is null && !searched)
                errors.Required(at + "/options", "A Select or Radio field needs options, optionsFrom, optionsSource or searchSource.");
            CheckOptionsAsked(f, at, errors);
            // a searched multiSelect may name optionsFrom: the known choices that label the chosen values (a prefilled recipient shows its name) and check the
            // post
            var searchable = f.Kind == FieldKind.MultiSelect || f.Kind == FieldKind.Select && !named;
            if (searched && (!searchable || listed))
                errors.Overlap(at + "/searchSource",
                    "searchSource belongs to a select or multiSelect field and replaces options (a multiSelect may name optionsFrom for the labels of its "
                    + "chosen values).");
            Depends(f, at + "/dependsOn");
            if (f.Ordered && (f.Kind != FieldKind.MultiSelect || searched))
                errors.Misplaced(at + "/ordered", "ordered belongs to a multiSelect field with options or optionsFrom.");
            if (searched && !ItemName.IsMatch(f.SearchSource!))
                errors.WrongPattern(at + "/searchSource", "searchSource is the name of a search type (letters and digits).");
        }

        private void Depends(FieldDescriptor f, string at)
        {
            var (on, source, argument) = (!string.IsNullOrEmpty(f.DependsOn), !string.IsNullOrEmpty(f.DependsSource), !string.IsNullOrEmpty(f.DependsArg));
            if (!on && !source && !argument) return;
            if (f.Kind != FieldKind.Select || !on || !source || !argument)
                errors.Misplaced(at, "dependsOn, dependsSource and dependsArg belong together on a select field.");
            else if (!names.Contains(f.DependsOn!) || f.DependsOn == f.Name) errors.UnknownField(at, $"The form has no other field '{f.DependsOn}'.");
        }

        private void ChoicesFromOnePlace(FieldDescriptor f, string at)
        {
            var (listed, named) = (f.Options is { Count: > 0 }, !string.IsNullOrEmpty(f.OptionsFrom));
            if (named && listed) errors.Overlap(at + "/optionsFrom", "A field takes its options from one place: options or optionsFrom, not both.");
            if (f.OptionsSource is not { } source) return;
            if (f.Kind is not (FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect) || named || listed || !string.IsNullOrEmpty(f.SearchSource))
                errors.Overlap(at + "/optionsSource", "optionsSource belongs to a select, radio or multiSelect field and replaces options and optionsFrom.");
            else if (source["kind"]?.ToString() is not ("provider" or "static"))
                errors.WrongPattern(at + "/optionsSource/kind", "optionsSource is the payload of a data source: kind provider or static.");
        }

        private void MergeFields(FieldDescriptor f, string where)
        {
            if (f.MergeFields is not { Count: > 0 }) return;
            if (f.Kind != FieldKind.RichText) errors.Misplaced(where, "mergeFields belong to a richText field.");
            foreach (var (merge, at) in Each(f.MergeFields, where))
            {
                Text(merge.Label, at + "/label");
                if (!Regex.IsMatch(merge.Value ?? "", "^[A-Za-z][A-Za-z0-9_.]*$"))
                    errors.WrongPattern(at + "/value", "A merge field name is a letter followed by letters, digits, dots or underscores.");
            }
        }

        // the source of a suggestion or a check is a data source of this host whose placeholders are {value} and fields of the form
        private void WatchSource(string? source, string at)
        {
            if (!PanelSource.IsMatch(source ?? ""))
            {
                errors.WrongPattern(at, "A suggestion or check reads a data source of this host: /d/{key} with its query; {value} takes the field's value, "
                    + "{name} another field.");
                return;
            }
            foreach (var name in Placeholder.Matches(source!).Select(m => m.Groups[1].Value))
                if (name != "value" && !names.Contains(name)) errors.UnknownField(at, $"The source names '{{{name}}}', which is not a field of the form.");
        }

        private void Suggest(FieldDescriptor f, FieldSuggest suggest, string at)
        {
            var onFirstLine = f.Kind == FieldKind.TextArea && suggest.FirstLine && f.ItemRows is null;   // R4: the first line of a plain text area
            if ((f.Kind != FieldKind.Text && !onFirstLine) || f.Hidden)
                errors.Misplaced(at, "suggest belongs to a shown text field, or to a text area (without item rows) with firstLine.");
            WatchSource(suggest.Source, at + "/source");
            if (suggest.Fill is not { Count: > 0 }) errors.Required(at + "/fill", "suggest fills at least one field.");
            foreach (var (target, itemValue) in suggest.Fill ?? new Dictionary<string, string>())
                if (!names.Contains(target) || target == f.Name || !ItemName.IsMatch(itemValue ?? ""))
                    errors.UnknownField(at + "/fill", $"fill maps another field of the form ('{target}') to a value of the item.");
            ItemValue(suggest.LabelField, at + "/labelField", "an item");
            Text(suggest.Ambiguous, at + "/ambiguous");
        }

        private void Check(FieldDescriptor f, FieldCheck check, string at)
        {
            var typed = f.Kind is FieldKind.Text or FieldKind.Number or FieldKind.Money or FieldKind.Date
                or FieldKind.Time or FieldKind.DateTime or FieldKind.Select;
            if (f.Hidden || !typed) errors.Misplaced(at, "check belongs to a shown text, number, date or select field.");
            WatchSource(check.Source, at + "/source");
            foreach (var (column, place) in Each(check.Columns, at + "/columns"))
                if (!ItemName.IsMatch(column ?? "")) errors.WrongPattern(place, "A column names a value of an item (letters and digits).");
            ItemValue(check.ToneField, at + "/toneField", "an item");
            if (check.Tones is not null && (check.ToneField is null || check.Tones.Values.Any(t => t is not ("success" or "danger" or "warning" or "info"))))
                errors.WrongPattern(at + "/tones", "tones map values of toneField to success, danger, warning or info.");
            Text(check.Found, at + "/found");
            Text(check.Empty, at + "/empty");
        }

        // the columns of an item-rows textarea
        private void ItemRows(FieldDescriptor f, FieldItemRows rows, string at)
        {
            if (f.Kind != FieldKind.TextArea) errors.Misplaced(at, "itemRows belongs to a textArea field.");
            if (rows.Columns is not { Count: > 0 and <= 8 }) errors.OutOfRange(at + "/columns", "itemRows has 1 to 8 columns.");
            Text(rows.Add, at + "/add");
            Text(rows.Remove, at + "/remove");
            Text(rows.NotCatalogued, at + "/notCatalogued");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (column, c) in Each(rows.Columns, at + "/columns"))
            {
                Text(column.Label, c + "/label");
                if (!ItemColumnKey.IsMatch(column.Key ?? ""))
                    errors.WrongPattern(c + "/key", "A column key is a lowercase letter followed by letters and digits.");
                else if (!keys.Add(column.Key)) errors.Duplicate(c + "/key", $"The column key '{column.Key}' is used twice.", "Def_Err_FormFieldDuplicate");
                ItemColumnSource(column, c);
            }
            foreach (var (column, c) in Each(rows.Columns, at + "/columns"))
                foreach (var (target, itemValue) in column.Fill ?? new Dictionary<string, string>())
                    if (!keys.Contains(target) || target == column.Key || !ItemName.IsMatch(itemValue ?? ""))
                        errors.UnknownField(c + "/fill", $"fill maps another column of the field ('{target}') to a value of the item.");
        }

        /// <summary>The kind of a column and where its values come from: a lookup reads a source by the typed text, a select has its options or reads them
        /// .</summary>
        private void ItemColumnSource(FieldItemColumn column, string at)
        {
            if (column.Kind is not ("text" or "number" or "lookup" or "select"))
                errors.WrongPattern(at + "/kind", "A column kind is text, number, lookup or select.");
            var (lookup, select) = (column.Kind == "lookup", column.Kind == "select");
            if (lookup && column.Source?.Contains("{q}", StringComparison.Ordinal) != true)
                errors.WrongPattern(at + "/source", "A lookup column reads a data source of this host: /d/{key} with its query; {q} takes the typed text.");
            if (select && (column.Source is null) == (column.Options is not { Count: > 0 }))
                errors.Required(at + "/options", "A select column has either options or a source.");
            if (!select && column.Options is not null) errors.Misplaced(at + "/options", "options belong to a select column.");
            foreach (var (option, place) in Each(column.Options, at + "/options")) Text(option.Label, place + "/label");
            var reads = lookup || select && column.Source is not null;
            if (reads)
            {
                if (!PanelSource.IsMatch(column.Source ?? ""))
                    errors.WrongPattern(at + "/source", "A column reads a data source of this host: /d/{key} with its query.");
                ItemValue(column.ValueField, at + "/valueField", "an item", optional: false);
                ItemValue(column.LabelField, at + "/labelField", "an item");
            }
            var sourced = column.Source is not null || column.ValueField is not null || column.LabelField is not null;
            if (!reads && sourced || !lookup && column.Fill is not null)
                errors.Misplaced(at + "/source", "source, valueField and labelField belong to a lookup or select column, fill to a lookup column.");
        }
    }
}

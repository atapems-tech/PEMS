using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (E1-A9 part b, A7): a model may adopt the dbo table of a platform entity instead of having a table of its own:
//   { "adopt": { "entity": "Order", "columns": { "title": "Title", "order-date": "OrderDate" },
//                "system": { "is-active": "IsActive", "created-at": "CreatedDate" }, "write": false },
//     "fields": [ { "slug": "title", "type": "text", ... }, { "slug": "order-date", "type": "date", ... } ] }
// The entity must be in the EntityCatalog; its table and the columns of the named properties come from the EF metadata at start (Register), never from free text. The schema applier
// plans no DDL for it (ModelSchemaPlanner). Every record path reads it through RecordSql (Quoted, Column, Sys) as it reads any model: id is the entity's key, each field and each
// mapped system column is the property's column. A model maps is-active and created-at (the derived list reads them); a writable one (write: true) maps every system column, and
// may not adopt an entity the catalog itself writes (one writer per table). A read-only adoption refuses every write (RecordWrites.ReadOnly).
// SCRUM-1302 (A8): a reference field may map to the entity's two columns, its key column and (where the entity has one) its type or module column with the value each target holds:
//   "columns": { "related": { "id": "RelatedId", "type": "RelatedType", "types": { "post.letter": "Letter", "sales.order": "Order" } } }
// A read composes the value target/id from them (a type value no target names reads empty); a write splits it into the two columns. With one target the type column may be left out.
// SCRUM-1323 (G-WA, writable adoption of a table without every system column): a writable adoption names every system column, each mapped to a property or to null when the table has no such
// column ("system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": null, "updated-by": "ModifiedBy" }); is-active and created-at are always
// properties. A write stamps only the columns the table has (HasSystem, Stamp). A field may keep the values the entity stores (its services and readers keep reading them) while the model
// sees its own slugs: "columns": { "status": { "column": "Status", "values": { "under-review": "UnderReview", ... } } }. A read gives the slug of a listed stored value (an unlisted one as
// stored); a write stores the listed value of a slug (an unlisted one as given).
// SCRUM-1250 (wave 2, P2): is-active and created-at may be mapped to null too, for a table that has no such column: the model then reads a constant (active; no creation time), is never
// switched off (no toggle, no deactivating delete) and an insert leaves the columns out. A name left out is still refused: the definition says what the table lacks.
// SCRUM-1250 (wave 2, P1): "base": "Document" adopts an entity mapped over two tables (table per type): the model reads one view [module].[model] over the child and the base table
// (ViewSql, made at start) and every write goes to the real table that owns each column (Parts, Owner; RecordAudit.UpdateAsync, RecordWrites.InsertAsync, RecordAudit.DeleteAsync).
// SCRUM-1250 (wave 2, P3): a field may live in a side table, in the one row picked by fixed values: "columns": { "title": { "child": "ArticleTranslation", "key": "ArticleId",
// "where": { "LanguageCode": "en" }, "column": "Title" } }. It reads as a sub-select and is written after the record's own row (RecordSideRows).
// SCRUM-1250 (wave 2, P4): a text field may be the list of the ids a join table links the record to: "columns": { "related": { "links": "RelatedArticle", "key": "ArticleId",
// "value": "RelatedArticleId", "exceptSelf": true, "set": { } } }. It reads as "3,7,12" (ascending) and a write replaces the record's link rows (RecordSideRows).
// SCRUM-1069: with "text" the rows are named texts, not ids: { "links": "PartProperty", "key": "PartId", "value": "Name", "text": "Value", "order": "Place", "separator": " = ",
// "always": { "name": "SUMMARY", "text": " " } } reads as one line per row, "SUMMARY = ...", and a write replaces the rows by the lines (a name once, in any case; always: the row a list always has).
// SCRUM-1250 (wave 2f, E0): a model may adopt a table without any CLR entity: "adopt": { "entity": "Order", "table": { "name": "Orders", "key": "OrderId" }, "columns": { "key": "Key" } }.
// The table, its key and the columns are the definition's own names (identifiers, bracketed at start; never free SQL); "entity" is then only the label of the audit trail and need not be in the
// catalog. A table-per-type table names its base: "table": { "name": "Invoices", "key": "DocumentId", "base": { "name": "Documents", "key": "DocumentId", "columns": [ "Title", "Status" ] } }, the
// base columns being the ones the base table owns (the model reads the view over both, as with "base" of an entity). No EF entity, no catalog row, no configuration, no DbSet is needed, so the
// class can be deleted from the model (an empty "forget" migration keeps the tables).
// SCRUM-1418: a field with no entry in "columns" has a column of its own in that table, [x-slug] (IsOwn, OwnColumns), which the schema applier adds. It is read and written as any mapped column. Until the
// table has it, it reads empty and takes no value (Waits).

/// <summary>The <c>adopt</c> of a model: the catalog entity, its field and system columns (slug to property), and whether the record engine may write it.</summary>
public sealed record ModelAdoption(string Entity, IReadOnlyDictionary<string, string> Columns, IReadOnlyDictionary<string, string> System, bool Write)
{
    /// <summary>The adoption of a valid <c>adopt</c> node; null when the model has none.</summary>
    public static ModelAdoption? Parse(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var store = AdoptedStore.Parse(o["table"]);   // SCRUM-1250 (wave 2f): a table named by the definition
        if ((Str(o["entity"]) ?? store?.Name) is not { } entity) return null;
        static Dictionary<string, string> Map(JsonNode? n) => (n as JsonObject ?? []).Where(p => Str(p.Value) is not null)
            .ToDictionary(p => p.Key, p => Str(p.Value)!, StringComparer.Ordinal);
        var references = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Reference: AdoptedReference.Parse(p.Value))).Where(p => p.Reference is not null)
            .ToDictionary(p => p.Key, p => p.Reference!, StringComparer.Ordinal);   // SCRUM-1302 (A8)
        var values = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Values: AdoptedValues.Parse(p.Value))).Where(p => p.Values is not null)
            .ToDictionary(p => p.Key, p => p.Values!, StringComparer.Ordinal);   // SCRUM-1323 (G-WA)
        var children = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Child: AdoptedChild.Parse(p.Value))).Where(p => p.Child is not null)
            .ToDictionary(p => p.Key, p => p.Child!, StringComparer.Ordinal);   // SCRUM-1250 (P3)
        var links = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Links: AdoptedLinks.Parse(p.Value))).Where(p => p.Links is not null)
            .ToDictionary(p => p.Key, p => p.Links!, StringComparer.Ordinal);   // SCRUM-1250 (P4)
        return new ModelAdoption(entity, Map(o["columns"]), Map(o["system"]), On(o["write"]))
        {
            Named = (o["columns"] as JsonObject ?? []).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
            References = references, Values = values, Children = children, Links = links, Store = store,
            Base = Str(o["base"]),   // SCRUM-1250 (P1)
            Absent = (o["system"] as JsonObject ?? []).Where(p => p.Value is null).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),   // SCRUM-1250 (P2)
        };
    }

    /// <summary>SCRUM-1418: every field <c>columns</c> has an entry for, also one that is not well formed (it is refused, never taken for a field without an entry).</summary>
    public IReadOnlySet<string> Named { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1418: the adoption with the old columns of the fields whose type changed (<see cref="FieldChange"/>) as they were mapped before; null when no field left its column.</summary>
    public ModelAdoption? Earlier { get; init; }

    /// <summary>SCRUM-1418: whether the field is none of the old table's columns, so it has a column of its own there (<see cref="ModelSql.OwnColumn"/>).</summary>
    public bool IsOwn(string field) => !Named.Contains(field) && !Columns.ContainsKey(field) && !Values.ContainsKey(field) && !References.ContainsKey(field) && !IsSide(field);

    /// <summary>SCRUM-1250 (wave 2f): the table the definition names (no CLR entity); null for an adoption of a catalog entity.</summary>
    public AdoptedStore? Store { get; init; }

    /// <summary>SCRUM-1250 (P1): the mapped base entity of a table-per-type <see cref="Entity"/> (its base table holds part of the columns); null for an entity on one table.</summary>
    public string? Base { get; init; }

    /// <summary>SCRUM-1250 (P2): the system slugs mapped to null: the table has no such column.</summary>
    public IReadOnlySet<string> Absent { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P3): the fields stored in a row of a side table, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedChild> Children { get; init; } = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P4): the fields that list the ids a join table links the record to, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedLinks> Links { get; init; } = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);

    /// <summary>SCRUM-1250 (P3, P4): whether the field is stored outside the record's own row (a side row or link rows), so the record's INSERT and UPDATE leave it out.</summary>
    public bool IsSide(string field) => Children.ContainsKey(field) || Links.ContainsKey(field);

    /// <summary>SCRUM-1323 (G-WA): the fields that keep the entity's stored values, slug to their map (a property name and slug to stored value).</summary>
    public IReadOnlyDictionary<string, AdoptedValues> Values { get; init; } = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);

    /// <summary>SCRUM-1302 (A8): the reference fields mapped to two columns of the entity, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedReference> References { get; init; } = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
}

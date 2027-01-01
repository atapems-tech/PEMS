using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1548, heavy: what the record engine writes beside the one record of a form, on SQL Server: the merge of a row set, the lines of a create, the save by a key, the people an effect
/// tells, and the rules people keep for themselves. Each test makes its own throwaway module (<see cref="ModelSqlHarness"/>). Synthetic slugs only.
/// </summary>
public sealed class RecordWritePartsSqlTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static string Text(string slug, int length = 200) => $$"""{ "slug": "{{slug}}", "type": "text", "maxLength": {{length}}, "title": { "fa": "متن", "en": "Text" } }""";

    private static string Number(string slug) => $$"""{ "slug": "{{slug}}", "type": "number", "title": { "fa": "عدد", "en": "Number" } }""";

    private static string Lookup(string slug, string model) => $$"""{ "slug": "{{slug}}", "type": "lookup", "target": "@module.{{model}}", "title": { "fa": "ردیف", "en": "Row" } }""";

    private static string Model(params string[] fields) => $$"""{ "fields": [ {{string.Join(", ", fields)}} ] }""";

    private static string Refusing(string when, string fa, string en, params string[] fields)
        => $$"""{ "fields": [ {{string.Join(", ", fields)}} ], "rules": [ { "when": "{{when}}", "message": { "fa": "{{fa}}", "en": "{{en}}" } } ] }""";

    private static Dictionary<string, string?> Values(params (string Name, string? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    private static JsonObject Parameters(ModelSqlHarness h, string json) => JsonNode.Parse(h.Own(json))!.AsObject();

    [Fact]
    public async Task A_merge_brings_the_rows_in_line_once_and_a_refused_one_writes_nothing()
    {
        await using var h = await ModelSqlHarness.StartAsync(
            ("stock", Refusing("values.quantity < 0", "موجودی منفی نمی‌شود.", "Stock cannot be negative.", Text("code"), Number("quantity"))),
            ("count", Model(Text("code"), Number("quantity"))), ("movement", Model(Lookup("stock", "stock"), Number("quantity"))), ("run", Model(Text("request"), Text("result"))));
        var parameters = Parameters(h, """
            { "model": "@module.stock",
              "sets": { "counted": { "model": "@module.count", "fields": { "code": "code", "quantity": "quantity" } } },
              "rows": "counted", "lock": "'@module'", "match": { "code": "code" },
              "cases": [
                { "when": "current == null", "count": "created", "write": "create", "set": { "code": "row.code", "quantity": "row.quantity" },
                  "children": [ { "model": "@module.movement", "link": "stock", "values": { "quantity": "row.quantity" } } ] },
                { "when": "row.quantity != current.quantity", "count": "updated", "write": "update", "set": { "quantity": "row.quantity" },
                  "children": [ { "model": "@module.movement", "link": "stock", "values": { "quantity": "row.quantity - current.quantity" } } ] },
                { "count": "unchanged" } ],
              "missing": [ { "when": "current.quantity != 0", "count": "emptied", "write": "update", "set": { "quantity": "0" } } ],
              "log": { "model": "@module.run", "key": { "request": "posted.request" }, "done": { "result": "'created ' + text(counts.created)" }, "failed": { "result": "error" } },
              "returns": { "created": "counts.created", "updated": "counts.updated", "emptied": "counts.emptied" } }
            """);
        Task<ActionOutcome> MergeAsync(string request) => h.RunAsync(new RecordMergeAction(h.Scopes), parameters, Values(("request", request)));
        static (string?, string?, string?) Counts(ActionOutcome done) => (done.Returned!["created"], done.Returned["updated"], done.Returned["emptied"]);
        await h.AddAsync("stock", ("code", "A"), ("quantity", "5"));
        await h.AddAsync("stock", ("code", "B"), ("quantity", "2"));
        var counted = await h.AddAsync("count", ("code", "A"), ("quantity", "7"));
        await h.AddAsync("count", ("code", "C"), ("quantity", "4"));

        Assert.Equal(("1", "1", "1"), Counts(await MergeAsync("first")));
        Assert.Equal(["A", "B", "C"], await h.ColumnAsync("stock", "code"));
        Assert.Equal(["7", "0", "4"], await h.ColumnAsync("stock", "quantity"));
        Assert.Equal(["2", "4"], await h.ColumnAsync("movement", "quantity"));

        Assert.Equal(("0", "0", "0"), Counts(await MergeAsync("second")));   // the same rows again change nothing
        Assert.True((await h.UpdateAsync("count", new JsonObject { ["quantity"] = "quantity" }, Values(("id", counted), ("quantity", "9")))).Ok);
        Assert.True((await MergeAsync("first")).Ok);   // the key of a request that was done: answered, not run again
        Assert.Equal(["7", "0", "4"], await h.ColumnAsync("stock", "quantity"));

        await h.AddAsync("count", ("code", "D"), ("quantity", "-1"));
        Assert.Equal("Stock cannot be negative.", (await MergeAsync("third")).FormError!.Resolve(English));
        Assert.Equal(["7", "0", "4"], await h.ColumnAsync("stock", "quantity"));   // the change of A before the refusal is undone
        Assert.Equal(["2", "4"], await h.ColumnAsync("movement", "quantity"));
        var results = await h.ColumnAsync("run", "result");
        Assert.Equal(["created 1", "created 0"], results.Take(2));
        Assert.Contains("Stock cannot be negative.", results[2]);
    }

    [Fact]
    public async Task The_typed_lines_of_a_create_are_its_rows_and_a_refused_line_leaves_no_record()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Model(Text("title"))), ("part", Model(Text("code"))),
            ("line", Refusing("values.quantity <= 0", "مقدار باید بیشتر از صفر باشد.", "The quantity is above zero.", Lookup("request", "request"), Lookup("part", "part"), Number("quantity"), Text("note"))));
        h.Source("part-of-code", """{ "kind": "grid", "provider": "record", "parameters": { "model": "@module.part", "fields": ["code"], "where": { "code": "param:code" } } }""");
        var parameters = Parameters(h, """
            { "model": "@module.request", "map": { "title": "title" },
              "lines": { "from": "lines", "model": "@module.line", "parent": "request", "separator": "|", "cells": ["code", "quantity", "note"],
                "find": { "source": "part-of-code", "param": "code", "cell": "code" }, "skip": "isEmpty(line.quantity)",
                "values": { "part": "found.id", "quantity": "number(line.quantity)", "note": "line.note" } } }
            """);
        Task<ActionOutcome> CreateAsync(string title, string lines) => h.RunAsync(new RecordCreateAction(h.Scopes), parameters, Values(("title", title), ("lines", lines)));
        var pump = await h.AddAsync("part", ("code", "P1"));
        var valve = await h.AddAsync("part", ("code", "P2"));

        var made = await CreateAsync("Kit", "P1 | 2 | first\r\n\r\nX9|1\nP2||no quantity\nP2|3|last\n");

        Assert.True(made.Ok);
        var id = made.Returned!["id"];
        Assert.Equal([id, id, id], await h.ColumnAsync("line", "request"));
        Assert.Equal([pump, null, valve], await h.ColumnAsync("line", "part"));   // a code no part has keeps its line, without a part
        Assert.Equal(["2", "1", "3"], await h.ColumnAsync("line", "quantity"));
        Assert.Equal(["first", null, "last"], await h.ColumnAsync("line", "note"));

        Assert.Equal("The quantity is above zero.", (await CreateAsync("Refused", "P1|1\nP2|0")).FormError!.Resolve(English));
        Assert.Equal(["Kit"], await h.ColumnAsync("request", "title"));
        Assert.Equal(3, (await h.ColumnAsync("line", "id")).Count);
    }

    [Fact]
    public async Task A_save_by_a_key_changes_keeps_refuses_or_removes_the_row_that_holds_it()
    {
        await using var h = await ModelSqlHarness.StartAsync(("setting", Model(Text("person"), Text("topic"), Text("value"))));
        Task<ActionOutcome> SaveAsync(string who, string value, string? onExisting = null)
        {
            var parameters = Parameters(h, """
                { "model": "@module.setting", "map": { "who": "person", "topic": "topic", "value": "value" }, "key": ["person", "topic"], "remove": "values.value == 'none'" }
                """);
            if (onExisting is not null) parameters["onExisting"] = onExisting;
            return h.RunAsync(new RecordSaveAction(h.Scopes), parameters, Values(("who", who), ("topic", "mail"), ("value", value)));
        }

        var first = await SaveAsync("ann", "on");
        Assert.True(first.Ok);
        Assert.True((await SaveAsync("bob", "on")).Ok);
        Assert.True((await SaveAsync("ann", "off")).Ok);
        Assert.Equal(["ann", "bob"], await h.ColumnAsync("setting", "person"));
        Assert.Equal(["off", "on"], await h.ColumnAsync("setting", "value"));

        Assert.Equal(first.Returned!["id"], (await SaveAsync("ann", "kept", "keep")).Returned!["id"]);
        Assert.Equal(RefusalTexts.Exists.Resolve(English), (await SaveAsync("ann", "refused", "refuse")).FormError!.Resolve(English));
        Assert.Equal(["off", "on"], await h.ColumnAsync("setting", "value"));

        Assert.True((await SaveAsync("ann", "none")).Ok);
        Assert.True((await SaveAsync("ann", "none")).Ok);   // nothing left to remove
        Assert.Equal(["bob"], await h.ColumnAsync("setting", "person"));
    }

    [Fact]
    public async Task A_change_tells_each_person_it_names_once_and_not_who_made_it()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Model(Text("title"), Text("state"), Number("owner"), Number("deputy"), Number("boss"))),
            ("watcher", Model(Lookup("request", "request"), Number("person"), Text("kind"))));
        var (owner, boss, main, side, gone) = (await h.UserAsync("owner"), await h.UserAsync("boss"), await h.UserAsync("main"), await h.UserAsync("side"), await h.UserAsync("gone", active: false));
        static string Id(PEMS.Persistence.Identity.ApplicationUser user) => user.Id.ToString(CultureInfo.InvariantCulture);
        var request = await h.AddAsync("request", ("title", "Pump"), ("state", "open"), ("owner", Id(owner)), ("boss", Id(boss)));
        var other = await h.AddAsync("request", ("title", "Valve"));
        foreach (var (of, person, kind) in new[] { (request, main, "main"), (request, main, "main"), (request, owner, "main"), (request, gone, "main"), (request, side, "side"), (other, side, "main") })
            await h.AddAsync("watcher", ("request", of), ("person", Id(person)), ("kind", kind));
        var parameters = Parameters(h, """
            { "model": "@module.request", "map": { "state": "state" },
              "after": [ { "kind": "notify", "exceptActor": true, "when": "values.state == 'done' and row.state != 'done'",
                "to": [ { "user": "owner" }, { "members": { "model": "@module.watcher", "match": { "request": "id" }, "user": "person", "where": { "kind": "main" } } },
                        { "firstOf": [ { "user": "deputy" }, { "user": "boss" } ] } ],
                "title": { "fa": "درخواست {title}", "en": "Request {title}" }, "text": { "fa": "وضعیت: {state}", "en": "State: {state}" }, "link": "/requests/{id}" } ] }
            """);
        Task<ActionOutcome> FinishAsync() => h.RunAsync(new RecordUpdateAction(h.Scopes), parameters, Values(("id", request), ("state", "done")), owner.UserName!);

        Assert.True((await FinishAsync()).Ok);
        Assert.Equal(new[] { boss.Id, main.Id }.Order(), h.Told.Sent.Select(s => s.UserId).Order());
        Assert.All(h.Told.Sent, s => Assert.Equal(("Request Pump", "State: done", "/requests/" + request), (s.Title, s.Message, s.Link)));

        Assert.True((await FinishAsync()).Ok);   // it was done already: nobody is told again
        Assert.Equal(2, h.Told.Sent.Count);
    }

    [Fact]
    public async Task A_persons_own_rules_act_in_their_name_and_a_broken_one_is_undone_alone()
    {
        await using var h = await ModelSqlHarness.StartAsync(
            ("request", Model(Text("title"), Number("receiver"), """{ "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } }""")),
            ("rule", Model(Number("owner"), Text("word"), Text("mark"), Number("sort"), Number("hits"))),
            ("mark", Refusing("values.text == 'bad'", "این نشان پذیرفته نیست.", "This mark is not accepted.", Lookup("request", "request"), Text("text"))));
        h.Workflow("request", """
            { "slug": "request",
              "statuses": [ { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true }, { "slug": "sent", "title": { "en": "Sent", "fa": "ارسال‌شده" }, "final": true } ],
              "transitions": [ { "slug": "send", "title": { "en": "Send", "fa": "ارسال" }, "from": [ "open" ], "to": "sent",
                "effects": [ { "kind": "personal-rules", "model": "@module.rule",
                  "rules": { "owner": "owner", "order": "sort", "to": [ { "user": "receiver" } ], "when": "contains(record.title, row.word)",
                    "then": [ { "kind": "create-record", "model": "@module.mark", "field": "request", "values": { "text": "'seen ' + row.mark" } },
                              { "kind": "create-record", "model": "@module.mark", "field": "request", "values": { "text": "row.mark" } } ],
                    "set": { "hits": "coalesce(row.hits, 0) + 1" } } } ] } ] }
            """);
        var (ann, bob) = (await h.UserAsync("ann"), await h.UserAsync("bob"));
        foreach (var (owner, word, mark, sort) in new[] { (ann, "Pump", "bad", "1"), (ann, "Pump", "urgent", "2"), (ann, "Valve", "other", "3"), (bob, "Pump", "his", "4") })
            await h.AddAsync("rule", ("owner", owner.Id.ToString(CultureInfo.InvariantCulture)), ("word", word), ("mark", mark), ("sort", sort));
        var id = await h.AddAsync("request", ("title", "Pump report"), ("receiver", ann.Id.ToString(CultureInfo.InvariantCulture)));

        Assert.True((await h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["model"] = h.Key("request") }, Values(("id", id), ("transition", "send")))).Ok);

        Assert.Equal(["sent"], await h.ColumnAsync("request", "stage"));
        Assert.Equal(["seen urgent", "urgent"], await h.ColumnAsync("mark", "text"));
        Assert.Equal([ann.UserName, ann.UserName], await h.ColumnAsync("mark", "created-by"));
        Assert.Equal([null, "1", null, null], await h.ColumnAsync("rule", "hits"));
    }
}

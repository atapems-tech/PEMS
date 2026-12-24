using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1381, heavy: the shipped steps of <c>intake-route</c> and <c>intake-reject</c> with the shipped row rules on SQL Server: a user without the review right reaches no file of another person.</summary>
public sealed class IntakeRightsSqlTests
{
    private const string File = """
        { "fields": [
            { "slug": "file-name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "uploaded-by", "type": "number", "title": { "fa": "بارگذارنده", "en": "Uploaded by" } },
            { "slug": "intake-stage", "type": "text", "maxLength": 50, "title": { "fa": "مرحله", "en": "Stage" } } ],
          "rowAccess": @rule }
        """;

    private const string Classification = """
        { "fields": [
            { "slug": "file", "type": "lookup", "target": "@module.file", "title": { "fa": "فایل", "en": "File" } },
            { "slug": "review-status", "type": "text", "maxLength": 50, "title": { "fa": "وضعیت", "en": "Status" } },
            { "slug": "reviewed-by", "type": "text", "maxLength": 100, "title": { "fa": "بازبین", "en": "Reviewer" } },
            { "slug": "reviewed-at", "type": "datetime", "title": { "fa": "زمان", "en": "Time" } } ],
          "rowAccess": @rule }
        """;

    /// <summary>The services of the harness, where only a Reviewer holds a right.</summary>
    private sealed class Rights(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new Scope(inner.CreateScope());

        private sealed class Scope(IServiceScope scope) : IServiceScope, IServiceProvider, IDefinitionAccess
        {
            public IServiceProvider ServiceProvider => this;
            public object? GetService(Type type) => type == typeof(IDefinitionAccess) ? this : scope.ServiceProvider.GetService(type);
            public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || roles.Contains("Reviewer"));
            public void Dispose() => scope.Dispose();
        }
    }

    private static string Shipped(string template, string model) => template.Replace("@rule", ShippedDefinitions.Payload("model", model)["access"]!["rowAccess"]!.ToJsonString(), StringComparison.Ordinal);

    [Fact]
    public async Task Nobody_routes_or_rejects_a_file_they_may_not_see()
    {
        await using var h = await ModelSqlHarness.StartAsync(("file", Shipped(File, "ai.file")), ("classification", Shipped(Classification, "ai.classification")));
        var file = (await h.CreateAsync("file", new JsonObject { ["name"] = "file-name", ["stage"] = "intake-stage" }, new Dictionary<string, string?> { ["name"] = "a.pdf", ["stage"] = "PendingManualClassification" })).Returned!["id"];
        Assert.True((await h.CreateAsync("classification", new JsonObject { ["file"] = "file", ["status"] = "review-status" }, new Dictionary<string, string?> { ["file"] = file, ["status"] = "Draft" })).Ok);
        var scopes = new Rights(h.Scopes);

        Task<ActionOutcome> Step(string action, int index, string role)
        {
            var parameters = (JsonObject)ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]![index]!["parameters"]!.DeepClone();
            parameters["recordType"] = h.Key(((string)parameters["recordType"]!)["ai.".Length..]);
            IActionHandler handler = index == 0 ? new RecordReadAction(scopes) : new RecordUpdateWhereAction(scopes);
            return handler.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["id"] = file, ["user"] = "sara" }, "en", [role], "sara", parameters), default);
        }

        Assert.False((await Step("intake-route", 0, "Clerk")).Ok);
        Assert.False((await Step("intake-reject", 0, "Clerk")).Ok);
        foreach (var step in new[] { 1, 2 }) await Step("intake-reject", step, "Clerk");   // even without the first step nothing changes
        Assert.Equal("PendingManualClassification", Assert.Single(await h.ColumnAsync("file", "intake-stage")));
        Assert.Equal("Draft", Assert.Single(await h.ColumnAsync("classification", "review-status")));

        Assert.True((await Step("intake-route", 0, "Reviewer")).Ok);
        foreach (var step in new[] { 0, 1, 2 }) Assert.True((await Step("intake-reject", step, "Reviewer")).Ok);
        Assert.Equal("Rejected", Assert.Single(await h.ColumnAsync("file", "intake-stage")));
        Assert.Equal("Rejected", Assert.Single(await h.ColumnAsync("classification", "review-status")));
    }
}

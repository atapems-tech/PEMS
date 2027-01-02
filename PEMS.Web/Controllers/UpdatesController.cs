using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Domain.Common;
using PEMS.Licensing;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Identity;
using PEMS.Shared.Updates;
using PEMS.UI;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;
using PEMS.Web.Updates;

namespace PEMS.Web.Controllers;

/// <summary>The page of the update, for the system administrator: send the file, see what it brings and what the trial found. The form
/// <c>update-start</c> begins it (<see cref="UpdateBeginAction"/>); the work itself goes on in the background (<see cref="UpdateWatch"/>,
/// <see cref="UpdateStart"/>, PEMS.Updater) and the page tells where it is.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
[Route("updates")]
public class UpdatesController(ProgramUpdates updates, WayBackOffer offer, LicenseManager licence, CodePages pages, ILogger<UpdatesController> log) : Controller
{
    private const string Page = "updates";   // of the screen admin.updates
    private static readonly UpdateStage[] Steps = [UpdateStage.Checked, UpdateStage.Tried, UpdateStage.Saved, UpdateStage.Switched, UpdateStage.Done];

    [HttpGet("")]
    public Task<ViewResult> Index() => ShowAsync();

    /// <summary>A piece of the file (pems-upload.js): where it belongs and how long the whole file is.</summary>
    [HttpPost("file")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(ProgramUpdates.PieceMb * ProgramUpdates.Mb)]
    public async Task<IActionResult> Piece(long at, long whole, CancellationToken ct)
        => updates.IsPossible && await updates.TakePieceAsync(Request.Body, at, whole, ct) ? NoContent() : Conflict();

    [HttpPost("check")]
    [ValidateAntiForgeryToken]
    public IActionResult Check()
    {
        if (updates.IsPossible) updates.Begins(User.Identity?.Name);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Looks at everything again, with the file that is here.</summary>
    [HttpPost("again")]
    [ValidateAntiForgeryToken]
    public IActionResult Again()
    {
        if (updates.Again()) log.LogInformation("{User} has the update checked again.", User.Identity?.Name);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Takes back the time, or gives the whole update up before it has begun.</summary>
    [HttpPost("give-up")]
    [ValidateAntiForgeryToken]
    public IActionResult GiveUp()
    {
        foreach (var stage in new[] { UpdateStage.Uploaded, UpdateStage.Checked, UpdateStage.Tried })
            if (updates.Goes(stage, UpdateStage.Refused, "GivenUp")) log.LogWarning("{User} gave the update up.", User.Identity?.Name);
        return RedirectToAction(nameof(Index));
    }

    private async Task<ViewResult> ShowAsync()
    {
        var state = updates.Now;
        var phase = !updates.IsPossible ? "impossible" : state switch
        {
            null or { IsOver: true } => "free", { Back: not null } => "back", { Stage: UpdateStage.Tried, StartAtUtc: null } => "ready", { Stage: UpdateStage.Tried } => "planned", _ => "busy",
        };
        Response.Headers.CacheControl = "no-store";
        if (phase is "busy" or "back" or "planned") Response.Headers["Refresh"] = phase == "planned" ? "15" : "3";   // the browser asks again by itself, without a script
        var until = phase == "free" && licence.Settings.Enforce ? (await licence.InspectAsync()).UpdatesUntil : null;   // told before a large file is sent
        var back = offer.Now();
        return await pages.ShowAsync(this, Page, new CodePageData
        {
            Values = new Dictionary<string, string?>
            {
                ["phase"] = phase, ["version"] = updates.Version, ["to"] = state?.To, ["ended"] = phase == "free" ? state?.Stage.ToString() : null,
                ["at"] = state?.StartAtUtc is { } at ? PemsDates.DateTime(Clock.Local(at)) : null, ["checks"] = updates.Checks.Count > 0 && state?.Stage != UpdateStage.Done ? "yes" : null,
                ["until"] = until is { } last ? PemsDates.Date(last.LocalDateTime) : null,
                ["back"] = back is null ? null : back.Value.Before.IsLossless ? "whole" : "loss", ["before"] = back?.Before.Version,
                ["backUntil"] = back is { } offered ? PemsDates.DateTime(Clock.Local(offered.UntilUtc)) : null,
                ["since"] = back is { Before: { IsLossless: false } before } ? Since(await offer.SinceAsync(before, HttpContext.RequestAborted)) : null,
            },
            Parts = Parts(state, phase),
        });
    }

    private Dictionary<string, object> Parts(UpdateState? state, string phase)
    {
        var parts = new Dictionary<string, object>();
        if (state is null) return parts;
        parts["steps"] = new { steps = StepsOf(state) };
        if (state.Fault is not null) parts["ended"] = new { message = Why(state) };
        if (state.IsOver) parts["report"] = new { values = ReportOf(state) };
        if (phase is "ready" && UpdateFile.Read(updates.FileOf(state), TrustedKeySet.OfThisBuild).List?.List.Changes is { } changes)
            parts["changes"] = new { text = TranslatableText.Of(("en", changes.En), ("fa", changes.Fa)) };
        return parts;
    }

    private TranslatableText Why(UpdateState state) => DefaultTexts.Format("update.fault." + state.Fault, state.Detail, updates.Version);

    /// <summary>What a way back with the old backup leaves out, by kind.</summary>
    private static string Since(IReadOnlyList<ChangedSince> changed)
        => string.Join("; ", changed.Select(c => Shown(DefaultTexts.Format("update.back.kind", c.Entity, c.Added, c.Changed)))) is { Length: > 0 } said ? said
            : Shown(DefaultTexts.Text("update.back.nothing"))!;

    private static string? Shown(TranslatableText? text) => text is null ? null : DefaultTexts.In(text, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <summary>What the page says when it is over: what came of it, the versions, how long it took, the backup and what the trial compared.</summary>
    private Dictionary<string, string?> ReportOf(UpdateState state)
    {
        TranslatableText Text(string name, params object?[] with) => DefaultTexts.Format("update.report." + name, with);
        string? Took(DateTime? fromUtc, DateTime? toUtc) => toUtc - fromUtc is { } time ? Shown(Text("minutes", PemsDates.Length(time))) : null;
        DateTime? At(UpdateStage stage) => state.Times.TryGetValue(stage, out var at) ? at : null;
        return new()
        {
            ["result"] = Shown(Text((state.Back is null ? "" : "Back.") + state.Stage, state.Stage == UpdateStage.Done ? state.To : updates.Version)), ["from"] = state.From ?? updates.Version, ["to"] = state.To,
            ["at"] = PemsDates.DateTime(Clock.Local(state.SinceUtc)), ["by"] = state.By,
            ["tried"] = Took(At(UpdateStage.Uploaded), At(UpdateStage.Tried) ?? state.SinceUtc),
            ["closed"] = At(UpdateStage.Saved) is null ? null : Took(state.StartAtUtc, state.SinceUtc),   // nobody could work from the start of the backup on
            ["backup"] = state.Backup,
            ["compared"] = updates.Trial is { Tables: > 0 } trial ? Shown(Text("compared", trial.Tables, trial.Rows.ToString("N0", CultureInfo.InvariantCulture))) : null,
        };
    }

    private static List<Step> StepsOf(UpdateState state)
    {
        var next = Steps.FirstOrDefault(s => !state.Times.ContainsKey(s) && (state.Back is null || s is not (UpdateStage.Checked or UpdateStage.Tried)), UpdateStage.Done);
        return Steps.Where(s => state.Back is null || s is not (UpdateStage.Checked or UpdateStage.Tried)).Select(stage => new Step
        {
            Label = DefaultTexts.Text("update.step." + stage),
            Detail = state.Times.TryGetValue(stage, out var at) ? TranslatableText.Literal(PemsDates.Time(Clock.Local(at)) ?? "")
                : stage == next && !state.IsOver && state.Stage != UpdateStage.Tried ? StartGate.SoFar(state.SinceUtc) : null,
            State = state.Times.ContainsKey(stage) ? StepState.Done : stage != next ? StepState.Upcoming
                : state.IsOver ? StepState.Rejected : state.Stage == UpdateStage.Tried ? StepState.Upcoming : StepState.Current,
        }).ToList();
    }
}

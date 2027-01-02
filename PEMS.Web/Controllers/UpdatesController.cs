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
using PEMS.Web.Definitions;
using PEMS.Web.Updates;

namespace PEMS.Web.Controllers;

/// <summary>The page of the update, for the system administrator: send the file, see what it brings and what the trial found. The form
/// <c>update-start</c> begins it (<see cref="UpdateBeginAction"/>); the work itself goes on in the background (<see cref="UpdateWatch"/>,
/// <see cref="UpdateStart"/>, PEMS.Updater) and the page tells where it is.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
[Route("updates")]
public class UpdatesController(ProgramUpdates updates, LicenseManager licence, CodePages pages, ILogger<UpdatesController> log) : Controller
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
            null or { IsOver: true } => "free", { Stage: UpdateStage.Tried, StartAtUtc: null } => "ready", { Stage: UpdateStage.Tried } => "planned", _ => "busy",
        };
        Response.Headers.CacheControl = "no-store";
        if (phase is "busy" or "planned") Response.Headers["Refresh"] = phase == "busy" ? "3" : "15";   // the browser asks again by itself, without a script
        var until = phase == "free" && licence.Settings.Enforce ? (await licence.InspectAsync()).UpdatesUntil : null;   // told before a large file is sent
        return await pages.ShowAsync(this, Page, new CodePageData
        {
            Values = new Dictionary<string, string?>
            {
                ["phase"] = phase, ["version"] = updates.Version, ["to"] = state?.To, ["ended"] = phase == "free" ? state?.Stage.ToString() : null,
                ["at"] = state?.StartAtUtc is { } at ? PemsDates.DateTime(Clock.Local(at)) : null, ["trial"] = phase == "ready" ? updates.Trial?.State.ToString() : null,
                ["until"] = until is { } last ? PemsDates.Date(last.LocalDateTime) : null,
                ["lines"] = state?.Fault == "Trial" ? string.Join("; ", updates.Trial?.Lines ?? []) : null,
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
        if (updates.Trial is { } trial) parts["trial"] = parts["trial-not"] = new { message = trial.Told };
        if (phase is "ready" && UpdateFile.Read(updates.FileOf(state), UpdateKeys.Embedded).List?.List.Changes is { } changes)
            parts["changes"] = new { text = TranslatableText.Of(("en", changes.En), ("fa", changes.Fa)) };
        return parts;
    }

    private TranslatableText Why(UpdateState state) => state is { Fault: "Trial" } && updates.Trial?.Told is { } told ? told
        : DefaultTexts.Format("update.fault." + state.Fault, state.Detail, updates.Version);

    private static List<Step> StepsOf(UpdateState state)
    {
        var next = Steps.FirstOrDefault(s => !state.Times.ContainsKey(s), UpdateStage.Done);
        return Steps.Select(stage => new Step
        {
            Label = DefaultTexts.Text("update.step." + stage),
            Detail = state.Times.TryGetValue(stage, out var at) ? TranslatableText.Literal(PemsDates.Time(Clock.Local(at)) ?? "") : null,
            State = state.Times.ContainsKey(stage) ? StepState.Done : stage != next ? StepState.Upcoming
                : state.IsOver ? StepState.Rejected : state.Stage == UpdateStage.Tried ? StepState.Upcoming : StepState.Current,
        }).ToList();
    }
}

using System.Globalization;
using PEMS.Application.Interfaces;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Work;

/// <summary>
/// SCRUM-1350: the location choices of the request form with their path (waits for the generic option path, SCRUM-1350 e09). The list, the page, the lifecycle and the conversion of a work request are
/// the model and the flow work.work-request.
/// </summary>
public sealed class WorkRequestFunctions(IFunctionalLocationService locations)
{
    private static string S(int id) => id.ToString(CultureInfo.InvariantCulture);

    [PEMS.Application.Common.PemsOperation("WorkRequestPage", "LocationChoices", "WorkRequest.Create")]
    public async Task<List<ReportChoiceRow>> LocationChoicesAsync() => (await locations.GetPickerListAsync()).Select(x => new ReportChoiceRow(S(x.FunctionalLocationId), x.Code + " " + x.PathBreadcrumb)).ToList();
}

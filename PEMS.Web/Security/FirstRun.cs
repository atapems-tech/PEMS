using PEMS.Licensing;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.Web.Configuration;

namespace PEMS.Web.Security;

public enum FirstRunStep { Administrator, Licence, Settings, Finish }

/// <summary>How far the setup of a new installation is. It begins when the setup page made the administrator and stands in one small file, so it goes on where
/// it stopped, also after a new start. Without the file there is nothing to do: an installation that is in use never sees it.</summary>
public sealed class FirstRun
{
    private readonly string _file;
    private readonly ILogger<FirstRun> _log;
    private volatile string? _now;

    public FirstRun(DataFolders folders, IHostEnvironment environment, LicensingSettings licensing, ILogger<FirstRun> log)
    {
        _file = Path.Combine(folders.Settings ?? Path.Combine(environment.ContentRootPath, "App_Data"), "first-run.txt");
        _log = log;
        Steps = Enum.GetValues<FirstRunStep>()
            .Where(s => s switch { FirstRunStep.Licence => licensing.Enforce, FirstRunStep.Settings => folders.Root is not null, _ => true }).ToList();
        if (File.Exists(_file)) _now = File.ReadAllText(_file).Trim();
    }

    /// <summary>The steps of this installation: the licence only where it is checked, the settings only where there is a data folder to keep them.</summary>
    public IReadOnlyList<FirstRunStep> Steps { get; }

    /// <summary>The step an administrator does next; null when the setup is done.</summary>
    public FirstRunStep? Now => Enum.TryParse<FirstRunStep>(_now, out var step) && Steps.Contains(step) ? step : null;

    public void Begins() => Keep(Steps[1]);

    /// <summary>Done or left for later; a second click on the same step changes nothing.</summary>
    public void GoesOn(FirstRunStep from)
    {
        if (Now == from) Keep(Steps.SkipWhile(s => s != from).Skip(1).Select(s => (FirstRunStep?)s).FirstOrDefault());
    }

    /// <summary>The steps as the page shows them while <paramref name="at"/> is open.</summary>
    public List<Step> Shown(FirstRunStep at) => Steps.Select(s => new Step
    {
        Label = DefaultTexts.Text("setup.step." + s),
        State = s < at ? StepState.Done : s == at ? StepState.Current : StepState.Upcoming,
    }).ToList();

    private void Keep(FirstRunStep? step)
    {
        _now = step?.ToString();
        try
        {
            if (_now is null) File.Delete(_file);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, _now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "The step of the setup could not be kept in {File}; after a new start the setup goes on from the step written there.", _file);
        }
    }
}

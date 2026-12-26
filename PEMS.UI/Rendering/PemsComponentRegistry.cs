using System.Collections.Concurrent;
using Microsoft.AspNetCore.Components;
using PEMS.UI.Components;

namespace PEMS.UI.Rendering;

/// <summary>Maps a component key ("field", "table", ...) to its component type. The only place that knows which type renders which key.</summary>
public interface IPemsComponentRegistry
{
    void Register(string key, Type componentType);
    Type Resolve(string key);
    /// <summary>Every registered key (for the component manifests and the catalog).</summary>
    IReadOnlyCollection<string> Keys { get; }
}

public sealed class PemsComponentRegistry : IPemsComponentRegistry
{
    private readonly ConcurrentDictionary<string, Type> _types = new(StringComparer.OrdinalIgnoreCase);

    public PemsComponentRegistry()
    {
        Register(UiKeys.Button, typeof(PemsButton));
        Register(UiKeys.Badge, typeof(PemsBadge));
        Register(UiKeys.Skeleton, typeof(PemsSkeleton));
        Register(UiKeys.FilePreview, typeof(PemsFilePreview));
        Register(UiKeys.EmptyState, typeof(PemsEmptyState));
        Register(UiKeys.ErrorState, typeof(PemsErrorState));
        Register(UiKeys.LoadingState, typeof(PemsLoadingState));
        Register(UiKeys.Field, typeof(PemsField));
        Register(UiKeys.Table, typeof(PemsTable));
        Register(UiKeys.Form, typeof(PemsForm));
        Register(UiKeys.FormSection, typeof(PemsFormSection));
        Register(UiKeys.ActionBar, typeof(PemsActionBar));
        Register(UiKeys.Alert, typeof(PemsAlert));
        Register(UiKeys.Modal, typeof(PemsModal));
        Register(UiKeys.Drawer, typeof(PemsDrawer));
        Register(UiKeys.ConfirmDialog, typeof(PemsConfirmDialog));
        Register(UiKeys.Tabs, typeof(PemsTabs));
        Register(UiKeys.Breadcrumb, typeof(PemsBreadcrumb));
        Register(UiKeys.Stepper, typeof(PemsStepper));
        Register(UiKeys.Menu, typeof(PemsMenu));
        Register(UiKeys.SidePanelNav, typeof(PemsSidePanelNav));
        Register(UiKeys.Card, typeof(PemsCard));
        Register(UiKeys.Progress, typeof(PemsProgress));
        Register(UiKeys.Spinner, typeof(PemsSpinner));
        Register(UiKeys.KpiTile, typeof(PemsKpiTile));
        Register(UiKeys.Chart, typeof(PemsChart));
        Register(UiKeys.Date, typeof(PemsDate));
        Register(UiKeys.ButtonFrame, typeof(PemsButtonFrame));
        Register(UiKeys.DropdownMenu, typeof(PemsDropdownMenu));
        Register(UiKeys.Nav, typeof(PemsNav));
        Register(UiKeys.Toast, typeof(PemsToast));
        Register(UiKeys.ScriptTemplates, typeof(PemsScriptTemplates));
        Register(UiKeys.Input, typeof(PemsInput));
        Register(UiKeys.Icon, typeof(PemsIcon));
        Register(UiKeys.Row, typeof(PemsRow));
        Register(UiKeys.Col, typeof(PemsCol));
        Register(UiKeys.DataGrid, typeof(PemsDataGrid));
        Register(UiKeys.DataView, typeof(PemsDataView));
        Register(UiKeys.RecordView, typeof(PemsRecordView));
        Register(UiKeys.Matrix, typeof(PemsMatrix));
        Register(UiKeys.LayeredDiagram, typeof(PemsLayeredDiagram));
        Register(UiKeys.ContentBlocks, typeof(PemsContentBlocks));
        Register(UiKeys.PageFilters, typeof(PemsPageFilters));
        Register(UiKeys.WorkflowHistory, typeof(PemsWorkflowHistory));
        Register(UiKeys.CommentsThread, typeof(PemsCommentsThread));
        Register(UiKeys.AuditTrail, typeof(PemsAuditTrail));
        Register(UiKeys.ActionButton, typeof(PemsActionButton));
        Register(UiKeys.SignaturePad, typeof(PemsSignaturePad));
        Register(UiKeys.ChatPanel, typeof(PemsChatPanel));
        Register(UiKeys.OrgChart, typeof(PemsOrgChart));
        Register(UiKeys.StatusPanel, typeof(PemsStatusPanel));
        Register(UiKeys.NotificationList, typeof(PemsNotificationList));
        Register(UiKeys.Sidebar, typeof(PemsSidebar));
        Register(UiKeys.ContextButton, typeof(PemsContextButton));
        Register(UiKeys.ContextDrawer, typeof(PemsContextDrawer));
        Register(UiKeys.Image, typeof(PemsImage));
        Register(UiKeys.ScriptIsland, typeof(PemsScriptIsland));
        Register(UiKeys.SecretReveal, typeof(PemsSecretReveal));
        Register(UiKeys.LanguageSwitch, typeof(PemsLanguageSwitch));
        Register(UiKeys.IconNotes, typeof(PemsIconNotes));
        Register(UiKeys.SecurityKeyForm, typeof(PemsSecurityKeyForm));
        Register(UiKeys.WorkflowActionBar, typeof(PemsWorkflowActionBar));
        Register(UiKeys.Pager, typeof(PemsPager));
        Register(UiKeys.ContentCard, typeof(PemsContentCard));
        Register(UiKeys.Flex, typeof(PemsFlex));
        Register(UiKeys.TabContent, typeof(PemsTabContent));
        Register(UiKeys.TabPane, typeof(PemsTabPane));
        Register(UiKeys.Tab, typeof(PemsTab));
        Register(UiKeys.NavLink, typeof(PemsNavLink));
        Register(UiKeys.Heading, typeof(PemsHeading));
        Register(UiKeys.Text, typeof(PemsText));
        Register(UiKeys.Link, typeof(PemsLink));
        Register(UiKeys.Bullet, typeof(PemsBullet));
        Register(UiKeys.Divider, typeof(PemsDivider));
        Register(UiKeys.StageDiagram, typeof(PemsStageDiagram));
        Register(UiKeys.FormFrame, typeof(PemsFormFrame));
        Register(UiKeys.StateBar, typeof(PemsStateBar));
        Register(UiKeys.SidePanel, typeof(PemsSidePanel));
        Register(UiKeys.CardList, typeof(PemsCardList));
        Register(UiKeys.StepDiagram, typeof(PemsStepDiagram));
    }

    public void Register(string key, Type componentType)
    {
        if (!typeof(IComponent).IsAssignableFrom(componentType))
            throw new ArgumentException($"{componentType.FullName} is not a component.", nameof(componentType));
        if (!_types.TryAdd(key, componentType) && _types[key] != componentType)
            throw new InvalidOperationException($"Component key '{key}' is already registered for {_types[key].FullName}.");
    }

    public IReadOnlyCollection<string> Keys => _types.Keys.ToList();

    public Type Resolve(string key) => _types.TryGetValue(key, out var t)
        ? t
        : throw new KeyNotFoundException($"No component is registered for key '{key}'.");
}

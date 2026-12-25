namespace PEMS.UI.Rendering;

/// <summary>
/// The component keys, the one vocabulary shared by views (through the <c>pems-*</c> tag helpers), descriptors and the dynamic page host (ADR-0013).
/// Code that needs a component by key uses these constants, never a string literal. <see cref="PemsComponentRegistry"/> maps each key to its type.
/// </summary>
public static class UiKeys
{
    public const string Button = "button";
    public const string Badge = "badge";
    public const string Skeleton = "skeleton";
    public const string FilePreview = "file-preview";
    public const string EmptyState = "empty-state";
    public const string ErrorState = "error-state";
    public const string LoadingState = "loading-state";
    public const string Field = "field";
    public const string Table = "table";
    public const string Form = "form";
    public const string FormSection = "form-section";
    public const string ActionBar = "action-bar";
    public const string Alert = "alert";
    public const string Modal = "modal";
    public const string Drawer = "drawer";
    public const string ConfirmDialog = "confirm-dialog";
    public const string Tabs = "tabs";
    public const string Breadcrumb = "breadcrumb";
    public const string Stepper = "stepper";
    public const string Menu = "menu";
    public const string SidePanelNav = "side-panel-nav";
    public const string Card = "card";
    public const string Progress = "progress";
    public const string Spinner = "spinner";
    public const string KpiTile = "kpi-tile";
    public const string Chart = "chart";
    public const string SignaturePad = "signature-pad";
    public const string ChatPanel = "chat-panel";
    public const string OrgChart = "pems-org-chart";
    public const string StatusPanel = "status-panel";
    public const string NotificationList = "notification-list";
    public const string Sidebar = "sidebar";
    public const string ContextButton = "context-button";
    public const string ContextDrawer = "context-drawer";
    public const string Image = "image";
    public const string ScriptIsland = "script-island";
    public const string SecretReveal = "secret-reveal";
    public const string LanguageSwitch = "language-switch";
    public const string IconNotes = "icon-notes";
    public const string SecurityKeyForm = "security-key-form";
    public const string Date = "date";
    public const string ButtonFrame = "button-frame";
    public const string DropdownMenu = "dropdown-menu";
    public const string Nav = "nav";
    public const string Toast = "toast";
    public const string ScriptTemplates = "script-templates";
    public const string Input = "input";
    public const string Icon = "icon";
    public const string Row = "row";
    public const string Col = "col";
    public const string DataGrid = "data-grid";
    public const string DataView = "data-view";
    public const string RecordView = "record-view";
    public const string Matrix = "matrix";
    public const string LayeredDiagram = "layered-diagram";   // SCRUM-1010
    public const string ContentBlocks = "content-blocks";
    public const string PageFilters = "page-filters";
    public const string WorkflowHistory = "workflow-history";
    public const string CommentsThread = "comments-thread";
    public const string AuditTrail = "audit-trail";
    public const string ActionButton = "action-button";
    public const string WorkflowActionBar = "workflow-action-bar";
    public const string Pager = "pager";
    public const string ContentCard = "content-card";
    public const string Flex = "flex";
    public const string TabContent = "tab-content";
    public const string TabPane = "tab-pane";
    public const string Tab = "tab";
    public const string NavLink = "nav-link";
    public const string Heading = "heading";
    public const string Text = "text";
    public const string Link = "link";
    public const string Bullet = "bullet";
    public const string Divider = "divider";
    public const string StageDiagram = "stage-diagram";
    public const string FormFrame = "form-frame";
}

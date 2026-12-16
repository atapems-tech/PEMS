# SCRUM-933 user details access views: parity manifest

Baseline `1cb3670a`: `Areas/Admin/Views/Users/Details.cshtml` (Access tab with Effective, Matrix, Simulator, SoD and Navigation views), `UsersController.Details`, `Simulate`, `SetPermissionAccess`. Current: `/p/users-details` (tabs restored by SCRUM-893, PR #727). Definition-only; the audit sites could not be signed in to in this session, so the browser lines stay open in the QA checklist.

| ID | Baseline item | Current before | Translation | Verdict |
|---|---|---|---|---|
| UA-01 | Effective view: the user's effective permissions | read-only grid | the same grid in the Access tab | Equivalent |
| UA-02 | Effective view editable: a change writes to the grants of the user's roles, after a note that it applies to every holder of the role | read only | the role-scope note above the access views; each role of the user has an "Edit permissions" row action that opens that role's matrix form (`permission-matrix-edit`, the same save as the full matrix) | Restored (per role; ticking a cell inside the effective grid itself waits for SCRUM-932's matrix inputs) |
| UA-03 | Matrix view: the permission matrix rows of the user's own roles, with a link to the full matrix | only the link to the full matrix | the role rows of the user (Roles tab) each open that role's matrix; the full matrix link stays | Restored |
| UA-04 | Simulator: resource, action, optional resource id, evaluated for this user, nothing written | a link to the generic simulator page (user id typed by hand) | in-page `page-filters` (user id kept hidden) and a grid over `authorization-simulate-grid` filtered by this user; read only | Restored (after Run the page opens on the first tab until a `defaultTab` input exists, SCRUM-938) |
| UA-05 | SoD and Navigation views | the same grids | in the Access tab with headings | Equivalent |

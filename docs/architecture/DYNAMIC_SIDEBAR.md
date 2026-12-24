# The side menu

The menu is made of definitions, kept as rows an administrator may change, and shown by rights (SCRUM-1387).

1. **Definitions.** A module writes its submenus, a model or a screen its place (section `menu`; inputs in guideline 15, "The place in the side menu"). `MenuSection.cs` serves each section as a definition of kind `menu`.
2. **Rows.** At start and after a publish `SidebarMenuSync` (`MenuDefinitions.cs`) syncs them into `NavigationMenuItems`. A row no administrator changed (`ModifiedDate` empty) follows the definition; a changed row keeps its place, icon, titles, badge and switch. Custom links of an administrator stay.
3. **Who sees what.** `MenuVisibility.cs` asks for each link the check of its address (`DefinitionPipeline.MayOpenAsync`), then the own condition of the entry, then the Show and Hide of an administrator per role (`NavigationVisibilityOverrides`: `ModuleKey` holds the key of the entry). Hidden is not refused, shown is not allowed: the page decides.
4. **Drawing.** `DynamicSidebarBuilder.cs` makes the tree for `<pems-sidebar>` and marks the entry whose page is open.
5. **Badges.** `NavigationBadges.cs`: own work, unread notifications, and `source:<slug>` for the count of a data source. `sidebar-badges.js` asks `GET /NavigationBadge/Counts`.

Administrator pages: *Navigation Menu* (order, place, titles, icon, badge, on and off, custom links) and *Navigation Visibility* (Show and Hide per role).

Tests: `MenuDefinitionsTests`, `MenuVisibilityTests`, `MenuByRoleTests` (every shipped role), `DynamicSidebarTests`, `DynamicSidebarSqlTests`.

# 11. Charts and dashboards: Bklit UI

Owner 2026-12-03. For everyone who makes or changes a dashboard, figure, chart or graph; nobody else needs it.

1. **First read the project's skill**, [Bklit UI](../../.agents/skills/bklit-ui/SKILL.md) (source: [`bklit/bklit-ui`](https://github.com/bklit/bklit-ui)). It is the first place to choose and compose a chart.
2. **Take the inventory**: the definition, its source, the registered component and its host. Choose the smallest chart that says the real figure.
3. **Reuse what is registered**: the component `chart` in a definition, `script-island` for a shipped bundle. Extend the closest one with a general input; no chart, style or script for one screen ([chapter 10](10-module-development-pattern.md) section 0.2).
4. **Real data with the rights and scope of the user**, and a table or text with the same content.
5. **Offline:** no chart, script, style, font or data from outside at run time. The library and its bundle stay in the repository and are served from `/dist/`.
6. **Licence:** the open package only, never output of the proprietary Studio. Licence and version stand in the licence inventory ([chapter 03](03-libraries-tools-and-research.md) section 1).
7. **Everything holds for a chart too:** fa and en, right-to-left, rights, small screens, reduced motion, keyboard and accessibility ([chapter 02](02-ui-and-components.md)).
8. **The pull request says**: the skill was read, which figure is shown and with which right, and which component was reused or extended.
9. Dashboards as a goal of their own start only on the owner's go (2026-12-24).

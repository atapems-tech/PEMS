# 11 - Bklit UI for dashboards and data visualization

Owner directive: **2026-12-03.** Applies to every agent and developer who creates or changes a dashboard, analytics page, KPI/stat card, chart, graph, or visualization in PEMS.

## 1. Mandatory skill

Before investigating, designing, or changing any in-scope UI, read and use the project-local [Bklit UI skill](../../.agents/skills/bklit-ui/SKILL.md). It is installed from the maintained [`bklit/bklit-ui`](https://github.com/bklit/bklit-ui) repository and is the first source for choosing and composing a data visualization.

This requirement applies to all agents, including agents whose primary task is data, backend, UI, QA, or rebaselining, when their work affects an in-scope surface. It does not require reading Bklit UI for work with no visualization change.

## 2. Required implementation order

1. Inventory the current PEMS definition, data source, registered component, and chart host.
2. Read `bklit-ui/SKILL.md` and select the smallest chart or visualization that communicates the real business metric.
3. Reuse the registered PEMS hosts: `<pems-chart>` for a chart and `script-island` for a shipped front-end bundle. Keep pages definition-driven.
4. Use real, permission-scoped data and provide the accessible table or equivalent text representation required by the existing chart host.
5. Extend the closest reusable PEMS/Bklit component only when its general inputs cannot express the requirement. A screen-specific chart, style, script, or exception is not allowed.

## 3. Product constraints

- The PEMS product remains offline: never load Bklit, a chart, font, stylesheet, script, or data from a CDN or hosted Bklit service at runtime.
- Keep Bklit source and the shipped bundle in the repository; use only assets served by PEMS under `/dist/`.
- Do not use the proprietary Bklit Studio output or services in the product. The Bklit UI chart components are MIT-licensed; record any added library/version in the licence inventory as required by guideline 03.
- Preserve Persian/English localization, RTL, authorization and scope filtering, responsive behavior, reduced-motion support, and keyboard/accessibility requirements.

## 4. Review checklist

Before handing over an in-scope change, confirm that:

- the Bklit UI skill was read and used;
- the visualization is backed by a real, authorized metric;
- an existing registered PEMS component was reused or a generic extension is documented;
- no external runtime dependency or screen-specific markup was introduced; and
- the visual and accessible representations agree in Persian and English.

Related standards: [02 UI and components](02-ui-and-components.md), [03 Libraries, tools and research](03-libraries-tools-and-research.md), and [10 Module development pattern](10-module-development-pattern.md).

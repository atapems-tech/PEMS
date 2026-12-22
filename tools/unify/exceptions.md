# Exceptions of the four-kinds conversion (SCRUM-1313)

Written by `tools/unify/convert.py`. Rule 5 of the ownership rules (docs/guidelines/14-four-kinds-structure.md): what no rule could place is listed here, and an agent places it by hand in `tools/unify/placements.json`, with the reason. The next run honours the placement and lists it under *Placed by hand*.

## Not placed

None.

## Placed by hand


## Container keys that differ from the default

- workflow `maturity-assessment`: the container key `maturity.assessment` is taken by workflow maturity.assessment, so it is `maturity.maturity-assessment`.
- workflow `productivity-assessment`: the container key `productivity.assessment` is taken by workflow productivity.assessment, so it is `productivity.productivity-assessment`.
- workflow `productivity-benchmark`: the container key `productivity.benchmark` is taken by workflow productivity.benchmark, so it is `productivity.productivity-benchmark`.
- workflow `productivity-change-need`: the container key `productivity.change-need` is taken by workflow productivity.change-need, so it is `productivity.productivity-change-need`.
- workflow `productivity-program`: the container key `productivity.program` is taken by workflow productivity.program, so it is `productivity.productivity-program`.
- workflow `productivity-project`: the container key `productivity.project` is taken by workflow productivity.project, so it is `productivity.productivity-project`.
- workflow `productivity-saving`: the container key `productivity.saving` is taken by workflow productivity.saving, so it is `productivity.productivity-saving`.

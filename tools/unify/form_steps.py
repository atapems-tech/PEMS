#!/usr/bin/env python3
"""A form that takes a step of the flow of its model, the same rules as PEMS.Application/Definitions/FormSteps.cs.

    python tools/unify/form_steps.py --write [module ...]    # writes these forms short (of every module when none is named)
    python tools/unify/form_steps.py --check [module ...]    # answers 1 when a form could be shorter

- `"step": "reject"`: the save takes this step on the posted record; a list names the steps of which the first that is offered is taken;
- `"step": { "take": "field:decision" }`: the step the user chose in that field of the form;
- an object says it in `take`, with what differs: `id` names the field with the record, `comment` the one with the reason, anything else belongs to the step;
- every other field of the form goes to the step under its own name; `values` says what differs, null leaves one out;
- what follows the step (`success`, `redirect`, `confirm`, ...) stands beside `step`, not in a `save`; null leaves a default out;
- no line for the record is needed: without one it is the hidden, required number the step works on. Any form names in `record` the records it carries in
  the same way: a field of the model it fills (`work-order`), or a name of its own (`id`, `lineId`);
- the form saves under the permission of the step, has one column and its title on the button, and goes back to the page of the record (the first of `detail`).

Steps written in the save run before it. An action without a handler takes a step the same way, after its own steps; it has no fields, so the reason is
named in `comment`. A form or an action is kept short only when it gives back the same. Standard library only.
"""
from __future__ import annotations

import sys

import model_sections as ms
from section_words import inputs

STEP, TAKE, COMMENT, ID, HANDLER, RECORD = "step", "take", "comment", "id", "workflow.transition", "record"
AFTER = inputs("action.after")   # what a form says beside its step for the action it saves with
MOVE = {"as": "move", "handler": HANDLER}


def whole_form(form: dict, m: ms.Model) -> dict:
    """The form with the step in its save and what every such form says."""
    if STEP not in form:
        if alone := sorted(AFTER & form.keys()):
            raise ValueError(f"{alone[0]} stands beside step, or in save")
        return form
    said = {k: v for k, v in form.items() if k in AFTER} | (form.get("save") or {})
    save = ms.over(save_defaults(form, said, m), said)
    move = step_shapes.whole_step(move_of(form[STEP], field_names(form, m)), m.record)
    own = {k: v for k, v in form.items() if k not in (STEP, *AFTER)}
    return ms.over(form_defaults(form), own) | {"save": {**save, "steps": [*(save.get("steps") or []), move]}}


def form_defaults(form: dict) -> dict:
    return {"columns": 1} | ({"submitLabel": form["title"]} if form.get("title") else {})


def save_defaults(form: dict, said: dict, m: ms.Model) -> dict:
    """The right of the step, and the page of the record the save goes back to."""
    right = form[STEP].get("permission") if isinstance(form[STEP], dict) else None
    page, record = m.record_page, record_of(form)
    back = page and record and said.get("redirectBack") is not True
    return ({"permission": right} if right else {}) | ({"redirect": f"/p/{page}?id={{{record}}}"} if back else {})


def record_of(form: dict) -> str | None:
    """The field of the form that names the record its step works on; None when it takes no step, or on a record it finds itself."""
    said = form.get(STEP) if isinstance(form.get(STEP), dict) else {}
    return (said.get(ID) or ID) if STEP in form and ID not in (said.get("values") or {}) else None


def carried(form: dict, m: ms.Model) -> list[tuple[str, str | None]]:
    """The records the form works on without asking for them, each with the field of the model it fills: those it names in `record`, and the one its step
    works on."""
    named = form.get(RECORD) or []
    out = {m.filled(r) if r in m.fields else r: r if r in m.fields else None for r in (named if isinstance(named, list) else [named])}
    if taken := record_of(form):
        out.setdefault(taken, None)
    return list(out.items())


def whole_action(entry: dict, record: str | None) -> dict:
    """The action with the step it names after its steps."""
    if STEP not in entry:
        return entry
    if "handler" in entry or "parameters" in entry:
        raise ValueError("step stands in an action that names no handler and no parameters")
    move = step_shapes.whole_step(move_of(entry[STEP], []), record)
    return {**{k: v for k, v in entry.items() if k != STEP}, "steps": [*(entry.get("steps") or []), move]}


def move_of(written, fields: list) -> dict:
    said = written if isinstance(written, dict) else {TAKE: written}
    take = said[TAKE]
    values = {ID: posted(said.get(ID) or ID), "transition": step_named(take)}
    if said.get(COMMENT):
        values[COMMENT] = posted(said[COMMENT])
    values = {f: posted(f) for f in fields if f not in (said.get(ID), said.get(COMMENT))} | values
    move = ms.over(MOVE, {k: v for k, v in said.items() if k not in (TAKE, ID, COMMENT)})
    return {**move, "values": ms.over(values, step_shapes.whole_values(said.get("values") or {}))}


def step_named(take) -> str:
    """The step by its name, the first offered of a list, or the one the user chose in a field of the form (`field:decision`)."""
    name = ",".join(take) if isinstance(take, list) else take
    return name if name.startswith("field:") else "literal:" + name


def posted(field: str) -> str:
    return "field:" + field


def field_names(form: dict, m: ms.Model) -> list:
    """The names the fields of the form are posted under."""
    asked = [f if isinstance(f, str) else f.get("name") or m.filled(f["field"]) for f in form.get("fields") or []
        if isinstance(f, str) or f.keys() & {"name", "field"}]
    return list(dict.fromkeys([name for name, _ in carried(form, m)] + asked))


# ------------------------------------------------------------------------------------------------------------------------------ writing short
def short_form(form: dict, m: ms.Model) -> dict:
    """The shortest way to write a form whose save ends with a step of the flow of its model."""
    new = unsaid(with_step(form, m), m)
    if new is form or form == new:
        return form
    old = whole_form(form, m) if STEP in form else {**form, "save": whole_steps(form["save"], m.record)}
    return new if ms.same(whole_form(new, m), old) and ms.size(new) < ms.size(form) else form


def unsaid(form: dict, m: ms.Model) -> dict:
    """A form with a step without what every such form says, and without its `save` as far as the form can say it."""
    save = form.get("save") or {}
    if STEP not in form or "use" in save or isinstance(form[STEP], dict) and TAKE not in form[STEP]:   # a shared piece says the rest
        return form
    usual, given = form_defaults(form), save_defaults(form, {**{k: v for k, v in form.items() if k in AFTER}, **save}, m)
    out = {}
    for name, value in form.items():
        if name == "save":
            out |= {k: v for k, v in save.items() if k in AFTER and given.get(k) != v}
            value = {k: v for k, v in save.items() if k not in AFTER and given.get(k) != v}
            if not value:
                continue
        if value != usual.get(name) and (name not in AFTER or given.get(name) != value):
            out[name] = value
    return out


def with_step(form: dict, m: ms.Model) -> dict:
    """The form whose save ends with a step of the flow, with that step in `step`; the defaults the form did not have are named null."""
    steps = (form.get("save") or {}).get("steps") if isinstance(form.get("save"), dict) and "handler" not in form["save"] else None
    if any("use" in f for f in form.get("fields") or [] if isinstance(f, dict)):   # the names of a shared line are not known here
        return form
    if STEP in form:
        if isinstance(form[STEP], dict) and TAKE not in form[STEP]:
            return form
        whole = step_shapes.whole_step(move_of(form[STEP], field_names(form, m)), m.record)
        return {**form, STEP: taken([whole], m.record, field_names(form, m)) or form[STEP]}
    said = taken(steps, m.record, field_names(form, m))
    if said is None:
        return form
    rest = {k: v for k, v in form["save"].items() if k != "steps"} | ({"steps": steps[:-1]} if len(steps) > 1 else {})
    new = {}
    for name, value in form.items():
        if name == "save":
            new[STEP] = said
            if not rest:
                continue
            value = rest
        new[name] = value
    left_out = {k: None for k in [*form_defaults(form), *save_defaults(new, rest, m)] if k not in form and k not in rest and k != "permission"}
    return new | left_out | ({"columns": 2} if "columns" in left_out else {})


def short_action(entry: dict, record: str | None) -> dict:
    """The shortest way to write an action whose last step is a step of the flow of its model."""
    steps = entry.get("steps")
    said = None if entry.keys() & {STEP, "handler", "parameters"} else taken(steps, record, [])
    if said is None:
        return entry
    new = {k: v for k, v in entry.items() if k != "steps"} | ({"steps": steps[:-1]} if len(steps) > 1 else {}) | {STEP: said}
    return new if ms.same(whole_action(new, record), whole_steps(entry, record)) and ms.size(new) < ms.size(entry) else entry


def taken(steps, record: str | None, fields: list):
    """What `step` says for the last of these steps; None when it takes no step of a flow. `fields` go to the step under their own names."""
    if not isinstance(steps, list) or not steps or not isinstance(steps[-1], dict):
        return None
    last = step_shapes.whole_step(steps[-1], record) if isinstance(steps[-1].get("handler"), str) else {}
    values = dict(last.get("values") or {})
    if last.get("handler") != HANDLER:
        return None
    chosen = values.get("transition")
    take = chosen if named(chosen, "field:") else named(chosen, "literal:")
    of, reason = (named(values.get(n), "field:") for n in (ID, COMMENT))
    if take is None or of is None:
        return None
    said = {TAKE: take.split(",") if "," in take else take}
    said |= {ID: of} if of != ID else {}
    said |= {COMMENT: reason} if reason not in (None, COMMENT) or reason and COMMENT not in fields else {}
    unsaid_values = {f: posted(f) for f in fields} | {ID: posted(of), "transition": values["transition"]} | ({COMMENT: posted(reason)} if reason else {})
    differ = {k: v for k, v in values.items() if unsaid_values.get(k) != v} | {f: None for f in fields if f not in values and f not in (of, reason)}
    said |= ({k: v for k, v in step_shapes.short_step({**last, "values": values | {ID: "field:id"}}, record).items() if MOVE.get(k) != v and k != "values"}
        | ({"values": differ} if differ else {}))
    return said[TAKE] if len(said) == 1 else said


def whole_steps(holder: dict, record: str | None) -> dict:
    """The save or the action with its last step written out."""
    return {**holder, "steps": [*holder["steps"][:-1], step_shapes.whole_step(holder["steps"][-1], record)]}


def named(value, kind: str) -> str | None:
    return value[len(kind):] if isinstance(value, str) and value.startswith(kind) and "{" not in value else None


def short(doc: dict) -> dict:
    """The container with the forms and actions that take a step written short."""
    m, payload = ms.Model(doc["key"], doc), dict(doc["payload"])
    record = m.record
    for section in (ms.FORM, "forms"):
        if isinstance(payload.get(section), dict):
            payload[section] = {k: short_form(e, m) if isinstance(e, dict) and "payload" not in e else e for k, e in payload[section].items()}
    for section in (*ms.SECTIONS, *ms.HELD):
        if isinstance(payload.get(section), dict):
            payload[section] = {k: with_actions(e, record) if isinstance(e, dict) else e for k, e in payload[section].items()}
    if isinstance(payload.get("actions"), dict):
        payload["actions"] = short_actions(payload["actions"], record)
    return {**doc, "payload": payload}


def with_actions(entry: dict, record: str | None) -> dict:
    return {**entry, "actions": short_actions(entry["actions"], record)} if isinstance(entry.get("actions"), dict) and "payload" not in entry else entry


def short_actions(actions: dict, record: str | None) -> dict:
    return {k: short_action(a, record) if isinstance(a, dict) and "payload" not in a else a for k, a in actions.items()}


import step_shapes  # noqa: E402

if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "forms", __doc__))

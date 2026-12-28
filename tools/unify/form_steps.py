#!/usr/bin/env python3
"""A form that takes a step of the flow of its model, the same rules as PEMS.Application/Definitions/FormSteps.cs.

    python tools/unify/form_steps.py --write [module ...]    # writes these forms short (of every module when none is named)
    python tools/unify/form_steps.py --check [module ...]    # answers 1 when a form could be shorter

- `"step": "reject"`: the save takes this step on the posted record; a list names the steps of which the first that is offered is taken;
- the field of the form called `comment` is the reason of the step;
- an object says it in `take`, with what differs: `id` and `comment` name other fields of the form, anything else belongs to the step;
- what follows the step (`success`, `redirect`, `confirm`, ...) stands beside `step`, not in a `save`;
- no line for the record is needed: without one it is the hidden, required number the step works on;
- a form that only takes the step and names no `submitLabel` has its title on the button.

Steps written in the save run before it. An action without a handler takes a step the same way, after its own steps; it has no fields, so the reason is
named in `comment`. A form or an action is kept short only when it gives back the same. Standard library only.
"""
from __future__ import annotations

import sys

import model_sections as ms
from section_words import inputs

STEP, TAKE, COMMENT, ID, HANDLER = "step", "take", "comment", "id", "workflow.transition"
AFTER = inputs("action.after")   # what a form says beside its step for the action it saves with
MOVE = {"as": "move", "handler": HANDLER}


def whole_form(form: dict, record: str | None) -> dict:
    """The form with the step in its save."""
    if STEP not in form:
        if alone := sorted(AFTER & form.keys()):
            raise ValueError(f"{alone[0]} stands beside step, or in save")
        return form
    save = {**{k: v for k, v in form.items() if k in AFTER}, **(form.get("save") or {})}
    move = step_shapes.whole_step(move_of(form[STEP], field_names(form)), record)
    button = {"submitLabel": form["title"]} if "steps" not in save and "submitLabel" not in form and form.get("title") else {}
    return {**{k: v for k, v in form.items() if k not in (STEP, *AFTER)}, **button, "save": {**save, "steps": [*(save.get("steps") or []), move]}}


def record_of(form: dict) -> str | None:
    """The field of the form that names the record its step works on; None when it takes no step, or on a record it finds itself."""
    said = form.get(STEP) if isinstance(form.get(STEP), dict) else {}
    return (said.get(ID) or ID) if STEP in form and ID not in (said.get("values") or {}) else None


def whole_action(entry: dict, record: str | None) -> dict:
    """The action with the step it names after its steps."""
    if STEP not in entry:
        return entry
    if "handler" in entry or "parameters" in entry:
        raise ValueError("step stands in an action that names no handler and no parameters")
    move = step_shapes.whole_step(move_of(entry[STEP], set()), record)
    return {**{k: v for k, v in entry.items() if k != STEP}, "steps": [*(entry.get("steps") or []), move]}


def move_of(written, fields: set) -> dict:
    said = written if isinstance(written, dict) else {TAKE: written}
    take = said[TAKE]
    values = {ID: posted(said.get(ID) or ID), "transition": "literal:" + (",".join(take) if isinstance(take, list) else take)}
    if reason := said.get(COMMENT) or (COMMENT if COMMENT in fields else None):
        values[COMMENT] = posted(reason)
    move = ms.over(MOVE, {k: v for k, v in said.items() if k not in (TAKE, ID, COMMENT)})
    return {**move, "values": ms.over(values, said.get("values") or {})}


def posted(field: str) -> str:
    return "field:" + field


def field_names(form: dict) -> set:
    return {f.get("name") if isinstance(f, dict) else f for f in form.get("fields") or []}


# ------------------------------------------------------------------------------------------------------------------------------ writing short
def short_form(form: dict, record: str | None) -> dict:
    """The shortest way to write a form whose save ends with a step of the flow of its model."""
    new = beside(with_step(form, record), record)
    if new is form or form == new:
        return form
    old = form if STEP in form else {**form, "save": whole_steps(form["save"], record)}
    return new if ms.same(whole_form(new, record), whole_form(old, record)) and ms.size(new) < ms.size(form) else form


def beside(form: dict, record: str | None) -> dict:
    """A form with a step without its `save`, as far as the form can say it, and without the button that says the title."""
    save = form.get("save") or {}
    if STEP not in form or "use" in save or isinstance(form[STEP], dict) and TAKE not in form[STEP]:   # a shared piece says the rest
        return form
    out = {}
    for name, value in form.items():
        if name == "save" and save:
            out |= {k: v for k, v in save.items() if k in AFTER}
            value = {k: v for k, v in save.items() if k not in AFTER}
            if not value:
                continue
        if name == "submitLabel" and value == form.get("title") and "steps" not in save:
            continue
        out[name] = value
    return out


def with_step(form: dict, record: str | None) -> dict:
    """The form whose save ends with a step of the flow, with that step in `step`."""
    steps = (form.get("save") or {}).get("steps") if isinstance(form.get("save"), dict) and "handler" not in form["save"] else None
    said = None if STEP in form else taken(steps, record, COMMENT)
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
    return new


def short_action(entry: dict, record: str | None) -> dict:
    """The shortest way to write an action whose last step is a step of the flow of its model."""
    steps = entry.get("steps")
    said = None if entry.keys() & {STEP, "handler", "parameters"} else taken(steps, record, None)
    if said is None:
        return entry
    new = {k: v for k, v in entry.items() if k != "steps"} | ({"steps": steps[:-1]} if len(steps) > 1 else {}) | {STEP: said}
    return new if ms.same(whole_action(new, record), whole_steps(entry, record)) and ms.size(new) < ms.size(entry) else entry


def taken(steps, record: str | None, usual: str | None):
    """What `step` says for the last of these steps; None when it takes no step of a flow. `usual` is the field that is the reason without a word."""
    if not isinstance(steps, list) or not steps or not isinstance(steps[-1], dict):
        return None
    last = step_shapes.whole_step(steps[-1], record) if isinstance(steps[-1].get("handler"), str) else {}
    values = dict(last.get("values") or {})
    if last.get("handler") != HANDLER:
        return None
    take, of, reason = (named(values.pop(n, None), kind) for n, kind in (("transition", "literal:"), (ID, "field:"), (COMMENT, "field:")))
    if take is None or of is None:
        return None
    said = {TAKE: take.split(",") if "," in take else take}
    said |= {ID: of} if of != ID else {}
    said |= {COMMENT: reason} if reason not in (None, usual) else {}
    said |= ({k: v for k, v in step_shapes.short_step({**last, "values": values | {ID: "field:id"}}, record).items() if MOVE.get(k) != v and k != "values"}
        | ({"values": values} if values else {}))
    return said[TAKE] if len(said) == 1 else said


def whole_steps(holder: dict, record: str | None) -> dict:
    """The save or the action with its last step written out."""
    return {**holder, "steps": [*holder["steps"][:-1], step_shapes.whole_step(holder["steps"][-1], record)]}


def named(value, kind: str) -> str | None:
    return value[len(kind):] if isinstance(value, str) and value.startswith(kind) and "{" not in value else None


def short(doc: dict) -> dict:
    """The container with the forms and actions that take a step written short."""
    record, payload = ms.Model(doc["key"], doc).record, dict(doc["payload"])
    for section in (ms.FORM, "forms"):
        if isinstance(payload.get(section), dict):
            payload[section] = {k: short_form(e, record) if isinstance(e, dict) and "payload" not in e else e for k, e in payload[section].items()}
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

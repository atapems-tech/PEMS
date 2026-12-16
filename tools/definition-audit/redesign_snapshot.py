#!/usr/bin/env python3
"""SCRUM-1270 (W3 pilot of SCRUM-1250): the resolved shape of one module, before or after its conversion to the redesign.

Reads the shipped definitions (PEMS.Persistence/Definitions/System) and the module menus (PEMS.Application/Definitions/ModuleMenus.Data.cs) of a checkout and writes one JSON
file with the screens, fields, permissions, workflow statuses and transitions, addresses and menu of the module, so a verifier can compare a before and an after file.

* Old kinds (record-type, page, form, action, data-source, reference-data, permission-set, workflow, route) are read as they are.
* New kinds (module, model, screen, workflow) are resolved the way the engine derives them (PEMS.Web/Definitions/ModelDefaults.cs: list, detail and form screens, the save, delete
  and export actions, the grid, the options, the addresses /m/x, /m/x/new, /m/x/{id}, /m/x/{id}/edit, /api/m/x and the permissions m.x.read, m.x.write, m.x.delete, m.s.read).
  A written screen wins: an arrangement (fields, sort) changes the derived screen, a whole page or form replaces it.

Usage: python tools/definition-audit/redesign_snapshot.py --root <checkout> --module survey --out docs/audit-snapshots/SCRUM-1250/survey-before.json
Synthetic data only: nothing is read from a database.

The reference is the C# surface test (SCRUM-1283): PEMS.Tests/Surface/SurfaceParityTests reads every module through the real engine and compares it with
PEMS.Tests/Surface/Goldens/<module>.json and Accepted/<module>.json (docs/testing/SURFACE_PARITY.md). This script re-implements the derivation in Python and is a quick look
only; where the two disagree, the C# test is right.
"""
import argparse
import glob
import json
import os
import re
import sys

OLD_KINDS = ["record-type", "page", "form", "action", "data-source", "reference-data", "permission-set", "workflow"]
SYSTEM_COLUMNS = ["id", "is-active", "created-at", "created-by", "updated-at", "updated-by", "row-version"]


def load(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def defs(root, kind):
    folder = os.path.join(root, "PEMS.Persistence", "Definitions", "System", kind)
    out = []
    for path in sorted(glob.glob(os.path.join(folder, "*", "*.json"))):
        d = load(path)
        d["_file"] = os.path.relpath(path, root).replace("\\", "/")
        out.append(d)
    return out


def text(t):
    if isinstance(t, dict):
        return {"en": t.get("en"), "fa": t.get("fa")}
    return t


def is_mine(key, module):
    return key == module or key.startswith(module + "-") or key.startswith(module + ".")


# ------------------------------------------------------------------ old kinds

def old_fields(rt):
    out = []
    for f in rt["payload"].get("fields", []):
        item = {"name": f["name"], "type": f.get("type"), "title": text(f.get("title"))}
        for k in ("required", "maxLength", "multiline", "precision", "scale", "min", "max", "default", "target", "unique", "compute", "searchable", "sortable", "rollup"):
            if k in f:
                item["formula" if k == "compute" else k] = f[k]
        out.append(item)
    return out


def columns_of(args):
    cols = []
    for c in args.get("columns", []):
        if c.get("key") == "_actions":
            continue
        cols.append({"key": c.get("key"), "header": text(c.get("header"))})
    return cols


def row_actions(args):
    for c in args.get("columns", []):
        if c.get("key") == "_actions":
            return [{"key": a.get("key"), "url": a.get("url"), "method": a.get("method"), "label": text(a.get("label"))} for a in c.get("actions", [])]
    return []


def regions(payload):
    out = []
    for region in (payload.get("regions") or {}).values():
        for part in region:
            inputs = part.get("inputs", {})
            item = {"id": part.get("id"), "component": part.get("component")}
            if "url" in inputs:
                item["url"] = inputs["url"]
            if "title" in inputs:
                item["title"] = text(inputs["title"])
            if "columns" in inputs:
                item["columns"] = columns_of(inputs)
                item["rowActions"] = row_actions(inputs)
            if "blocks" in inputs:
                item["links"] = [{"href": b.get("href"), "text": text(b.get("text"))} for b in inputs["blocks"] if b.get("type") == "link"]
            out.append(item)
    return out


def old_page(d, key, payload, title):
    screen = {"address": "/p/" + key, "kind": "page", "key": key, "source": d["_file"], "title": text(title), "permission": payload.get("permission"), "layout": payload.get("layout")}
    if payload.get("route"):
        screen["publicRoute"] = "/" + payload["route"]
    if payload.get("template") == "entity-list":
        args = payload.get("args", {})
        screen.update({"template": "entity-list", "dataSource": args.get("url"), "columns": columns_of(args), "rowActions": row_actions(args), "newUrl": args.get("newUrl"), "newLabel": text(args.get("newLabel"))})
    else:
        screen["parts"] = regions(payload)
    return screen


def form_fields(payload):
    return [{"name": f.get("name"), "kind": f.get("kind"), "label": text(f.get("label")), "required": f.get("required", False), "hidden": f.get("hidden", False),
             "optionsFrom": f.get("optionsFrom"), "min": f.get("min"), "max": f.get("max"), "maxLength": f.get("maxLength")} for f in payload.get("fields", [])]


def form_screens(address_key, source, payload, title, permission=None):
    base = {"address": "/f/" + address_key, "kind": "form", "key": address_key, "source": source, "openIn": payload.get("openIn"), "permission": payload.get("permission", permission)}
    modes = payload.get("modes")
    if not modes:
        return [dict(base, mode="single", title=text(payload.get("title") or title), actionKey=payload.get("actionKey"), fields=form_fields(payload))]
    out = []
    for mode, over in modes.items():
        if over is False:
            continue   # SCRUM-1270: a mode the form does not offer has no address
        fields = [f for f in form_fields(payload) if not (over.get("fields") and f["name"] in over["fields"] and over["fields"][f["name"]] is None)]
        addr = base["address"] + ("/{id}" if mode == "edit" else "")
        out.append(dict(base, address=addr, mode=mode, title=text(over.get("title") or payload.get("title") or title), actionKey=over.get("actionKey") or payload.get("actionKey"), fields=fields))
    return out


def menu_items(root, module):
    path = os.path.join(root, "PEMS.Application", "Definitions", "ModuleMenus.Data.cs")
    if not os.path.exists(path):
        return None
    src = open(path, encoding="utf-8").read()
    m = re.search(r'new\("' + re.escape(module) + r'",\s*"([^"]*)",\s*(\d+),\s*"""(.*?)""".*?Items:\s*\[(.*?)\]\),', src, re.S)
    if not m:
        return None
    items = []
    for line in m.group(4).splitlines():
        line = line.strip()
        if not line.startswith("new("):
            continue
        item = {"order": int(re.match(r"new\((\d+)", line).group(1))}
        for name in ("Page", "Url", "Rule", "Icon", "Key", "Form"):
            v = re.search(name + r':\s*"([^"]*)"', line)
            if v:
                item[name.lower()] = v.group(1)
        t = re.search(r'Title:\s*"""(.*?)"""', line)
        if t:
            item["title"] = json.loads(t.group(1))
        items.append(item)
    return {"section": module, "rule": m.group(1), "order": int(m.group(2)), "title": json.loads(m.group(3)), "items": items}


def redirect_rows(root, module):
    rows = []
    for d in defs(root, "route"):
        payload = d["payload"]
        for r in payload.get("routes", [payload]):
            target = r.get("target", "")
            if module in r.get("pattern", "") or target.startswith("/" + module + "/") or ("/" + module + "-") in target or ("/" + module + ".") in target:
                rows.append({"pattern": "/" + r.get("pattern", ""), "target": target, "query": r.get("query"), "permanent": r.get("permanent", False)})
    return rows


# ------------------------------------------------------------------ new kinds (resolved as ModelDefaults derives them)

def label_column(f):
    return f["slug"] + "_label" if f["type"] in ("lookup", "choice", "status") else f["slug"]


def model_info(d):
    module, slug = d["key"].split(".", 1)
    fields = [f for f in d["payload"].get("fields", []) if not f.get("retired")]
    return {"module": module, "slug": slug, "key": d["key"], "title": text(d.get("title")), "payload": d["payload"], "fields": fields, "address": "/" + module + "/" + slug}


def pick(model, names, keep_system=False):
    if names is None:
        return list(model["fields"])
    out = []
    for n in names:
        f = next((x for x in model["fields"] if x["slug"] == n), None)
        if f is not None:
            out.append(f)
        elif keep_system and n in ("created-at", "updated-at"):
            out.append({"slug": n, "type": "datetime", "title": {"en": "Created" if n == "created-at" else "Changed", "fa": "ایجاد" if n == "created-at" else "تغییر"}})
    return out


def form_offer(model, form_screen, forms):
    """SCRUM-1270: the modes the form m.x really offers at /m/x/new and /m/x/{id}/edit (DerivedModelStore.FormOfferAsync, FormOffer): the stored form m.x, else the form screen's whole form,
    else the derived form; a mode the form sets to false (FormModes.Offers) or the form screen's modes leave out is not offered, and modes [] is no form."""
    stored = next((d for d in forms if d["key"] == model["key"]), None)
    if stored is not None:
        form, screen_modes = stored["payload"], None
    elif form_screen is not None:
        form, screen_modes = form_screen["payload"].get("form") or {}, form_screen["payload"].get("modes")
    else:
        form, screen_modes = {}, None
    if screen_modes == []:
        return {"create": False, "edit": False}
    modes = form.get("modes") if isinstance(form.get("modes"), dict) else {}
    return {mode: modes.get(mode) is not False and (screen_modes is None or mode in screen_modes) for mode in ("create", "edit")}


def derived_list(model, screen, offer=None, detail_screen=None):
    names = screen["payload"].get("fields") if screen else None
    cols = [{"key": label_column(f), "header": text(f.get("shortTitle") or f.get("title"))} for f in pick(model, names, keep_system=True) if not f.get("multiline")]   # SCRUM-1270: the short title
    sort = (screen["payload"].get("sort") if screen else None) or "-created-at"
    sp = screen["payload"] if screen else {}
    # SCRUM-1270: each button carries its action's permission; open the detail screen's (a whole page names its own)
    detail_page = detail_screen["payload"].get("page") if detail_screen else None
    open_action = {"key": "open", "url": model["address"] + "/{id}", "permission": (detail_page or {}).get("permission") or model["key"] + ".read"}
    if sp.get("openLabel"):   # SCRUM-1270: the screen's texts (its title is the heading, newLabel and openLabel the buttons)
        open_action["label"] = text(sp["openLabel"])
    buttons = sp.get("buttons")   # SCRUM-1270: the buttons the list offers (all when not given)

    def offers(name):
        if name == "new" and not (offer or {}).get("create", True) or name == "edit" and not (offer or {}).get("edit", True):
            return False   # SCRUM-1270: new and edit only while the form offers them
        return buttons is None or name in buttons
    row = [a for a in (open_action, {"key": "edit", "url": model["address"] + "/{id}/edit", "permission": model["key"] + ".write"},
                       {"key": "delete", "url": "/a/" + model["key"] + ".delete", "method": "post", "permission": model["key"] + ".delete"}) if offers(a["key"])]
    out = {"address": model["address"], "kind": "page", "key": model["key"], "source": ("screen " + screen["key"]) if screen else "derived",
           "title": text(screen.get("title")) if screen and screen.get("title") else model["title"], "permission": model["key"] + ".read", "template": "entity-list",
           "dataSource": "/d/" + model["key"], "columns": cols, "rowActions": row}
    if offers("new"):
        out["newUrl"] = model["address"] + "/new"
        out["newPermission"] = model["key"] + ".write"
    if offers("export"):
        out["exportUrl"] = "/api" + model["address"] + "/export"
    out["sort"] = sort
    if offers("new") and sp.get("newLabel"):
        out["newLabel"] = text(sp["newLabel"])
    return out


def derived_detail(model, screen, offer=None):
    names = screen["payload"].get("fields") if screen else None
    out = {"address": model["address"] + "/{id}", "kind": "page", "key": model["key"] + "._detail", "source": ("screen " + screen["key"]) if screen else "derived",
           "title": text(screen.get("title")) if screen and screen.get("title") else model["title"], "permission": model["key"] + ".read", "template": "entity-details",
           "fields": [{"key": label_column(f), "label": text(f.get("title"))} for f in pick(model, names)], "back": model["address"]}
    if (offer or {}).get("edit", True):   # SCRUM-1270: the edit button only while the form offers edit, shown to who may save
        out["edit"] = model["address"] + "/{id}/edit"
        out["editPermission"] = model["key"] + ".write"
    return out


def derived_form(model, screen):
    names = screen["payload"].get("fields") if screen else None
    if screen is not None and screen["payload"].get("modes") == []:
        return []   # SCRUM-1270: a form screen with no modes: the model has no derived form
    fields = []
    for f in pick(model, names):
        if f["type"] in ("status", "file"):
            continue
        item = {"name": f["slug"], "type": f["type"], "label": text(f.get("title")), "required": bool(f.get("required")) and not f.get("formula") and not f.get("rollup")}
        if f.get("formula") or f.get("rollup"):
            item["readOnly"] = True
        fields.append(item)
    out = []
    sp = screen["payload"] if screen else {}
    for mode, addr in (("create", model["address"] + "/new"), ("edit", model["address"] + "/{id}/edit")):
        if sp.get("modes") is not None and mode not in sp["modes"]:
            continue   # SCRUM-1270: a mode the form screen leaves out is false in the form: its address is not found
        item = {"address": addr, "kind": "form", "key": model["key"], "mode": mode, "source": ("screen " + screen["key"]) if screen else "derived",
                "permission": model["key"] + ".write", "actionKey": model["key"] + ".save", "fields": fields}
        if (sp.get("titles") or {}).get(mode):   # SCRUM-1270: the screen's titles of the two modes, and where the form opens
            item["title"] = text(sp["titles"][mode])
        if sp.get("openIn"):
            item["openIn"] = sp["openIn"]
        out.append(item)
    return out


def whole_page(address, key, screen, permission):
    page = screen["payload"]["page"]
    item = {"address": address, "kind": "page", "key": key, "source": "screen " + screen["key"] + " (whole page)", "title": text(screen.get("title")),
            "permission": page.get("permission", permission), "layout": page.get("layout")}
    if page.get("template") == "entity-list":
        args = page.get("args", {})
        item.update({"template": "entity-list", "dataSource": args.get("url"), "columns": columns_of(args), "rowActions": row_actions(args), "newUrl": args.get("newUrl")})
    else:
        item["parts"] = regions(page)
    return item


def whole_form(model_address, key, screen, permission, model=None):
    form = screen["payload"]["form"]
    out = []
    only = screen["payload"].get("modes")   # SCRUM-1270: the screen's modes hold for its own form too
    if only == []:
        return out
    choices = {f["slug"]: [c["slug"] for c in f.get("choices", [])] for f in (model or {}).get("fields", []) if f.get("type") == "choice"}
    for f in form_screens(key, "screen " + screen["key"] + " (whole form)", form, screen.get("title"), permission):
        for field in f.get("fields", []):   # SCRUM-1270: a choice field of the model lists the model's choices (ModelDefaults.FillChoices)
            raw = next((x for x in form.get("fields", []) if x.get("name") == field["name"]), {})
            if field["name"] in choices and "options" not in raw and not raw.get("optionsFrom"):
                field["choices"] = choices[field["name"]]
        if f.get("mode") == "single":   # one form for both: the new and the edit address
            for mode, addr in (("create", model_address + "/new"), ("edit", model_address + "/{id}/edit")):
                if only is None or mode in only:
                    out.append(dict(f, address=addr, mode=mode))
            continue
        if only is not None and f.get("mode") not in only:
            continue
        f["address"] = (model_address + "/{id}/edit") if f.get("mode") == "edit" else (model_address + "/new")
        out.append(f)
    return out


def apply_mode(form, mode):
    """The form as it is in one mode (PEMS.Application/Definitions/FormModes.cs): the mode's properties merged over the form, a field set to null left out."""
    modes = form.get("modes")
    if not isinstance(modes, dict):
        return form
    out = json.loads(json.dumps({k: v for k, v in form.items() if k != "modes"}))
    patch = modes.get(mode)
    if not isinstance(patch, dict):
        return out

    def merge(target, name, value):
        if value is None:
            target.pop(name, None)
        elif isinstance(value, dict) and isinstance(target.get(name), dict):
            for k, v in value.items():
                merge(target[name], k, v)
        else:
            target[name] = json.loads(json.dumps(value))
    for name, value in patch.items():
        if name in ("id", "permission", "modes"):
            continue
        if name == "fields":
            if isinstance(value, dict):
                kept = []
                for f in out.get("fields", []):
                    if f.get("name") in value and value[f.get("name")] is None:
                        continue
                    if isinstance(value.get(f.get("name")), dict):
                        for k, v in value[f.get("name")].items():
                            merge(f, k, v)
                    kept.append(f)
                out["fields"] = kept
            continue
        merge(out, name, value)
    return out


def saved(f):
    return f["type"] not in ("status", "file") and not f.get("formula") and not f.get("rollup")


def save_exposure(model, screens, forms):
    """SCRUM-1270: what the forms of a model offer its derived save m.x.save (ModelDefaults.cs, DerivedModelStore.ExposureAsync): the fields each mode writes, or None when no form offers it."""
    key = model["key"] + ".save"
    modes = {"create": None, "edit": None}

    def offer(form, only=None):
        for mode in ("create", "edit"):
            if only is not None and mode not in only:
                continue   # SCRUM-1270: a form screen's modes leave a mode out
            eff = apply_mode(form, mode)
            if eff.get("actionKey") != key:
                continue
            names = modes[mode] if modes[mode] is not None else []
            for f in eff.get("fields", []):
                if f.get("name") and f["name"] not in names:
                    names.append(f["name"])
            modes[mode] = names

    def derived(names):
        return {"actionKey": key, "fields": [{"name": f["slug"]} for f in pick(model, names) if f["type"] not in ("status", "file")]}
    written, form_screen = False, False
    for s in screens:
        if not s["key"].startswith(model["key"] + ".") or s["key"].count(".") != 2:
            continue
        sp = s["payload"]
        if isinstance(sp.get("form"), dict):
            offer(sp["form"])
        elif sp.get("purpose") == "form":
            offer(derived(sp.get("fields")), sp.get("modes"))
        else:
            continue
        form_screen = form_screen or sp.get("purpose") == "form"
        written = True
    for d in forms:
        if key in json.dumps(d["payload"]):
            offer(d["payload"])
            written = True
    by_slug = {f["slug"]: f for f in model["fields"]}

    def fields(names):
        return None if names is None else [n for n in names if n in by_slug and saved(by_slug[n])]
    if not written:
        everything = [f["slug"] for f in model["fields"] if saved(f)]
        return {"create": everything, "edit": everything, "afterSave": None}
    if not form_screen:
        offer(derived(None))
    frm = screen_of(screens, model["key"], "form")
    return {"create": fields(modes["create"]), "edit": fields(modes["edit"]), "afterSave": frm["payload"].get("afterSave") if frm else None}


def offered(model, verb, own_screens, written):
    """SCRUM-1270: whether a screen offers the derived action m.x.delete or m.x.export (DerivedModelStore.OfferedAsync, the old engine's rule: a key no screen uses is not derived):
    a model with no screen of its own offers both; else a derived list of the model whose buttons name it (every button while no list screen arranges /m/x), or a written screen, page or
    form that names /a/m.x.{verb} or "actionKey": "m.x.{verb}" (the export also /api/m/x/export)."""
    mine = [s for s in own_screens if s["key"].startswith(model["key"] + ".") and s["key"].count(".") == 2]
    if not mine:
        return True
    pages = {d["key"] for d in written if d.get("kind") == "page"}
    lists = [s for s in mine if s["payload"].get("purpose") == "list"]
    if not lists and model["key"] not in pages:
        return True
    chosen = screen_of(own_screens, model["key"], "list")
    for s in lists:
        buttons = s["payload"].get("buttons")
        served = s["key"] not in pages or (chosen is s and model["key"] not in pages)
        if "page" not in s["payload"] and (buttons is None or verb in buttons) and served:
            return True
    action = model["key"] + "." + verb
    names = [r"/a/" + re.escape(action) + r"(?![a-z0-9._-])", r'"actionKey"\s*:\s*"' + re.escape(action) + '"']
    if verb == "export":
        names.append(r"/api" + re.escape(model["address"]) + r"/export(?![a-z0-9._-])")
    for d in written:
        text_ = json.dumps(d["payload"], ensure_ascii=False)
        if any(re.search(n, text_) for n in names):
            return True
    return False


def screen_of(screens, model_key, purpose):
    candidates = [s for s in screens if s["key"].startswith(model_key + ".") and s["key"].count(".") == 2 and s["payload"].get("purpose") == purpose]
    candidates.sort(key=lambda s: (0 if s["key"] == model_key + "." + purpose else 1, s["key"]))
    return candidates[0] if candidates else None


# ------------------------------------------------------------------ the snapshot

def snapshot(root, module):
    out = {"module": module, "tool": "tools/definition-audit/redesign_snapshot.py", "screens": [], "data": [], "permissions": {}, "workflows": [], "addresses": [], "menu": None,
           "referenceData": [], "redirects": [], "files": []}

    # old kinds
    for kind in OLD_KINDS:
        for d in defs(root, kind):
            if is_mine(d["key"], module):
                out["files"].append(d["_file"])
    for d in defs(root, "record-type"):
        if not is_mine(d["key"], module):
            continue
        p = d["payload"]
        out["data"].append({"key": d["key"], "kind": "record-type", "table": "[mod].[" + d["key"].replace("-", "_") + "]", "title": text(d.get("title")), "titleField": p.get("titleField"),
                            "fields": old_fields(d), "rules": [{"when": r.get("when"), "field": r.get("field"), "message": text(r.get("message"))} for r in p.get("rules", [])],
                            "rowAccess": p.get("rowAccess"), "defaults": p.get("defaults"), "permissions": p.get("permissions"), "listPage": p.get("listPage")})
    for d in defs(root, "page"):
        if not is_mine(d["key"], module):
            continue
        out["screens"].append(old_page(d, d["key"], d["payload"], d.get("title")))
        det = d["payload"].get("details")
        if det:
            dk = d["key"] + "-details"
            screen = old_page(d, dk, det["payload"], det.get("title"))
            screen["address"] = "/p/" + dk + "?id={id}"
            out["screens"].append(screen)
    for d in defs(root, "form"):
        if is_mine(d["key"], module):
            out["screens"].extend(form_screens(d["key"], d["_file"], d["payload"], d.get("title")))
    for d in defs(root, "action"):
        if is_mine(d["key"], module):
            p = d["payload"]
            out["addresses"].append({"address": "/a/" + d["key"], "method": "POST", "kind": "action", "handler": p.get("handler") or p.get("kind"), "redirect": p.get("redirect"),
                                     "redirectBack": p.get("redirectBack", False), "permission": p.get("permission")})
    for d in defs(root, "data-source"):
        if is_mine(d["key"], module):
            p = d["payload"]
            par = p.get("parameters", {})
            out["addresses"].append({"address": "/d/" + d["key"], "method": "GET", "kind": "data-source", "provider": p.get("provider"), "recordType": par.get("recordType"),
                                     "fields": par.get("fields"), "groupBy": par.get("groupBy"), "measures": [m.get("name") for m in par.get("measures", [])] or None,
                                     "filterable": par.get("filterable"), "permission": p.get("permission")})   # SCRUM-1270: who may read it (none: the record type's or model's read)
    for d in defs(root, "reference-data"):
        if is_mine(d["key"], module):
            for lst in d["payload"].get("lists", [d["payload"]]):
                out["referenceData"].append({"list": lst.get("key"), "recordType": lst.get("recordType"), "sample": lst.get("sample", False), "rows": [r.get("key") for r in lst.get("rows", [])]})
    for d in defs(root, "permission-set"):
        if is_mine(d["key"], module):
            p = d["payload"]
            out["permissions"]["set"] = d["key"]
            out["permissions"]["names"] = [x["name"] for x in p.get("permissions", [])]
            out["permissions"]["roles"] = [x["name"] for x in p.get("roles", [])]
            out["permissions"]["grants"] = p.get("grants", [])
            if p.get("replaces"):   # SCRUM-1270: the old permissions whose grants are carried to the derived ones
                out["permissions"]["replaces"] = p["replaces"]
    for d in defs(root, "workflow"):
        if is_mine(d["key"], module) and "." not in d["key"]:
            p = d["payload"]
            out["workflows"].append({"key": d["key"], "statuses": [s.get("key") or s.get("slug") for s in p.get("statuses", p.get("states", []))],
                                     "transitions": [t.get("key") or t.get("slug") for t in p.get("transitions", [])]})

    # new kinds
    modules = [d for d in defs(root, "module") if d["key"] == module]
    if modules:
        out["moduleDefinition"] = {"file": modules[0]["_file"], "payload": modules[0]["payload"]}
    models = [model_info(d) for d in defs(root, "model") if d["key"].startswith(module + ".")]
    screens = [d for d in defs(root, "screen") if d["key"].startswith(module + ".")]
    all_screens, stored_forms = defs(root, "screen"), defs(root, "form")
    written = all_screens + [dict(d, kind="page") for d in defs(root, "page")] + stored_forms   # SCRUM-1270: what may name a derived action
    for d in defs(root, "model") + defs(root, "screen") + defs(root, "action") + defs(root, "data-source"):
        if d["key"].startswith(module + ".") and d["_file"] not in out["files"]:
            out["files"].append(d["_file"])
    new_permissions = []
    for m in models:
        p = m["payload"]
        out["data"].append({"key": m["key"], "kind": "model", "table": "[" + m["module"] + "].[" + m["slug"] + "]", "title": m["title"], "titleField": p.get("titleField"),
                            "fields": [{k: v for k, v in f.items()} for f in m["fields"]], "rules": [{"when": r.get("when"), "field": r.get("field"), "message": text(r.get("message"))} for r in p.get("rules", [])],
                            "rowAccess": p.get("rowAccess"), "legacy": p.get("legacy"),
                            "permissions": {"read": m["key"] + ".read", "create": m["key"] + ".write", "edit": m["key"] + ".write", "delete": m["key"] + ".delete"}})
        new_permissions += [m["key"] + ".read", m["key"] + ".write", m["key"] + ".delete"]
        lst, det, frm = screen_of(screens, m["key"], "list"), screen_of(screens, m["key"], "detail"), screen_of(screens, m["key"], "form")
        offer = form_offer(m, frm, stored_forms)   # SCRUM-1270: new and edit follow the modes the form m.x really offers
        out["screens"].append(whole_page(m["address"], m["key"], lst, m["key"] + ".read") if lst and "page" in lst["payload"] else derived_list(m, lst, offer, det))
        if det and "page" in det["payload"]:
            out["screens"].append(whole_page(m["address"] + "/{id}", m["key"] + "._detail", det, m["key"] + ".read"))
        else:
            out["screens"].append(derived_detail(m, det, offer))
        out["screens"].extend(whole_form(m["address"], m["key"], frm, m["key"] + ".write", m) if frm and "form" in frm["payload"] else derived_form(m, frm))
        # SCRUM-1270: the save writes what the forms offer it, mode by mode; none when they all post elsewhere
        exposure = save_exposure(m, screens, stored_forms)
        if exposure["create"] is not None or exposure["edit"] is not None:
            out["addresses"].append({"address": "/a/" + m["key"] + ".save", "method": "POST", "kind": "action (derived)", "handler": "record.save", "permission": m["key"] + ".write",
                                     "create": exposure["create"] if exposure["create"] is not None else False, "edit": exposure["edit"] if exposure["edit"] is not None else False,
                                     "redirect": m["address"] if exposure["afterSave"] == "list" else m["address"] + "/{id}"})
        offers = {verb: offered(m, verb, all_screens, written) for verb in ("delete", "export")}   # SCRUM-1270: only while a screen offers them
        for verb, handler in (("delete", "record.delete"), ("export", "file.export")):
            if offers[verb]:
                out["addresses"].append({"address": "/a/" + m["key"] + "." + verb, "method": "POST", "kind": "action (derived)", "handler": handler,
                                         "permission": m["key"] + (".read" if verb == "export" else ".delete")})
        if not offers["delete"]:   # SCRUM-1270: no derived delete, no delete of the table (a model's rows are deleted through m.x.delete only)
            next(d for d in out["data"] if d["key"] == m["key"])["permissions"]["delete"] = None
        out["addresses"].append({"address": "/d/" + m["key"], "method": "GET", "kind": "data-source (derived grid)", "permission": m["key"] + ".read"})
        out["addresses"].append({"address": "/d/" + m["key"] + ".options", "method": "GET", "kind": "data-source (derived options)", "label": p.get("titleField")})
        methods = ["GET"] + (["POST"] if exposure["create"] is not None else []) + (["PUT"] if exposure["edit"] is not None else []) + (["DELETE"] if offers["delete"] else [])
        out["addresses"].append({"address": "/api" + m["address"], "method": " ".join(methods), "kind": "api (derived)"})
        if offers["export"]:
            out["addresses"].append({"address": "/api" + m["address"] + "/export", "method": "GET", "kind": "api (derived export)", "permission": m["key"] + ".read"})
        for f in m["fields"]:
            if f.get("choices"):
                out["referenceData"].append({"choicesOf": m["key"] + "." + f["slug"], "choices": [c["slug"] for c in f["choices"]]})
    model_keys = {m["key"] for m in models}
    for s in screens:
        parts = s["key"].split(".")
        if len(parts) == 2 and s["key"] not in model_keys:   # a module screen m.s
            perm = s["key"] + ".read"
            new_permissions.append(perm)
            if "page" in s["payload"]:
                out["screens"].append(whole_page("/" + parts[0] + "/" + parts[1], s["key"], s, perm))
        elif len(parts) == 3 and parts[2] not in ("list", "detail", "form"):
            out["screens"].append({"address": "/" + parts[0] + "/" + parts[1] + "/" + parts[2], "kind": "screen", "key": s["key"], "purpose": s["payload"].get("purpose")})
    if models:
        out["permissions"]["derived"] = sorted(set(new_permissions))
    for d in defs(root, "workflow"):
        if d["key"].startswith(module + "."):
            p = d["payload"]
            out["workflows"].append({"key": d["key"], "statuses": [s.get("slug") for s in p.get("statuses", [])], "transitions": [t.get("slug") for t in p.get("transitions", [])]})
    for s in out["screens"]:
        out["addresses"].append({"address": s["address"], "method": "GET", "kind": s["kind"], "key": s["key"]})
        if s.get("publicRoute"):
            out["addresses"].append({"address": s["publicRoute"], "method": "GET", "kind": "public route", "target": "/p/" + s["key"]})
    out["menu"] = menu_items(root, module)
    out["redirects"] = redirect_rows(root, module)
    out["files"].sort()
    out["access"] = access(out)
    return out


def access(out):
    """What each role of the module may do: per table read, create, edit and delete, per screen open, per menu link see (SystemAdmin may do everything and is left out)."""
    held = {}
    for g in out["permissions"].get("grants", []):
        for r in g.get("roles", []):
            held.setdefault(r, set()).add(g["permission"])
    result = {}
    for role in out["permissions"].get("roles") or []:
        mine = held.get(role, set())
        tables = {}
        for d in out["data"]:
            perms = d.get("permissions") or {}
            tables[d["key"]] = {verb: perms.get(verb) in mine for verb in ("read", "create", "edit", "delete")}
            if d.get("rowAccess"):
                rules = d["rowAccess"] if isinstance(d["rowAccess"], list) else d["rowAccess"].get("rules", [])
                rule = next((r for r in rules if role in r.get("roles", [])), None)
                tables[d["key"]]["rows"] = "none" if rule is None else ("all" if not rule.get("where") else rule["where"])
        screens = {}
        for s in out["screens"]:
            p = s.get("permission")
            screens[s["address"]] = True if p is None else p in mine
        buttons = {}   # SCRUM-1270: the derived buttons each role sees on a screen it may open (a button that names a permission is shown only with it)
        for s in out["screens"]:
            if not screens.get(s["address"]) or s.get("source", "").endswith("(whole page)"):
                continue
            seen = [a["key"] for a in s.get("rowActions") or [] if a.get("permission") is None or a["permission"] in mine]
            if s.get("newUrl") and (s.get("newPermission") is None or s["newPermission"] in mine):
                seen.insert(0, "new")
            if s.get("exportUrl"):
                seen.append("export")
            if s.get("edit") and (s.get("editPermission") is None or s["editPermission"] in mine):
                seen.append("edit")
            if s.get("template") in ("entity-list", "entity-details"):
                buttons[s["address"]] = seen
        menu = {}
        if out.get("menu"):
            for item in out["menu"]["items"]:
                rule = item.get("rule") or out["menu"]["rule"]
                menu[item.get("url") or item.get("page")] = rule.startswith("Perm:") and rule[5:] in mine
        result[role] = {"tables": tables, "screens": screens, "buttons": buttons, "menu": menu}
    return result


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", required=True)
    ap.add_argument("--module", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    data = snapshot(a.root, a.module)
    os.makedirs(os.path.dirname(a.out), exist_ok=True)
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(f"{a.out}: {len(data['screens'])} screens, {len(data['data'])} data, {len(data['addresses'])} addresses", file=sys.stderr)


if __name__ == "__main__":
    main()

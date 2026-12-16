"""SCRUM-767: checks the rehearsal import files without a build (python check_rehearsal.py, standard library only).

The rules are the ones the server applies when the files are imported and when the package ships them:
- the content hash of DefinitionService (SHA-256 of the payload as compact JSON with the property names sorted, ordinal);
- the key patterns of DefinitionService and the menu, form and permission-set kind rules (MenuDefinitionKind,
  FormDefinitionKind, PermissionSetKind) that these files use;
- every label has fa and en, and the fa text is Persian;
- nothing collides with a product definition, menu item or permission, and the menu parent exists in the product sidebar;
- step 3 (roll back) puts the form and the page back to their step 1 content and hides the menu item with a Flag rule.
Exit code 0 and "all checks passed" when the files are good; otherwise every problem is printed."""
import hashlib, json, pathlib, re, sys

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parents[2]
SYSTEM = REPO / "PEMS.Persistence" / "Definitions" / "System"
KEY = re.compile(r"^[a-z0-9]+([._-][a-z0-9]+)*$")
APP_KEY = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
ICON = re.compile(r"^bi-[a-z0-9-]{1,50}$")
PERMISSION = re.compile(r"^[A-Z][A-Za-z0-9]*\.[A-Za-z][A-Za-z0-9]{0,63}$")
ROLE = re.compile(r"^[A-Za-z][A-Za-z0-9]*(\.[A-Za-z][A-Za-z0-9]*){0,3}$")
PERSIAN = re.compile(r"[؀-ۿ]")
ATOMS = {"Always", "Module", "CmmsItem", "Flag", "Role", "Perm", "RoleAction"}
problems = []


def bad(where, what):
    problems.append(f"{where}: {what}")


def label(value, where):
    if not isinstance(value, dict) or not value.get("en") or not value.get("fa"):
        bad(where, "needs both en and fa")
    elif not PERSIAN.search(value["fa"]):
        bad(where, "the fa text is not Persian")
    elif PERSIAN.search(value["en"]):
        bad(where, "the en text has Persian in it")


def rule_ok(rule):
    for atom in re.split(r"[|&]", rule or ""):
        kind, _, arg = atom.strip().partition(":")
        if kind not in ATOMS or (kind == "Always") != (arg == "") or (kind in ("Perm", "RoleAction") and not re.fullmatch(r"[^.]+\.[^.]+", arg)):
            return False
    return bool(rule)


def product(kind):
    return {json.loads(f.read_text(encoding="utf-8"))["key"]: f for f in (SYSTEM / kind).rglob("*.json")}


product_menu_keys = {i["key"] for f in (SYSTEM / "menu").rglob("*.json") for i in json.loads(f.read_text(encoding="utf-8"))["payload"]["items"]}
product_permissions = {p["name"] for f in (SYSTEM / "permission-set").rglob("*.json") for p in json.loads(f.read_text(encoding="utf-8"))["payload"]["permissions"]}

steps = {}
for path in sorted(HERE.glob("rehearsal-767-step*.pems-definitions.json")):
    package = json.loads(path.read_text(encoding="utf-8"))
    step = path.name.split("-")[2].split(".")[0]
    steps[step] = {(i["kind"], i["key"]): i for i in package["items"]}
    if package.get("format") != "pems.definitions/1":
        bad(path.name, "format is not pems.definitions/1")
    for n, item in enumerate(package["items"]):
        at = f"{path.name} item {n} ({item['kind']}/{item['key']})"
        canonical = json.dumps(item["payload"], ensure_ascii=False, sort_keys=True, separators=(",", ":"))
        if hashlib.sha256(canonical.encode("utf-8")).hexdigest() != item["contentHash"]:
            bad(at, "contentHash does not match the payload (run make_import_files.py)")
        if not KEY.match(item["key"]) or not APP_KEY.match(item["appKey"]):
            bad(at, "key or appKey is not valid")
        if not item["key"].startswith("rehearsal-767"):
            bad(at, "not a synthetic rehearsal key")
        if item["key"] in product(item["kind"]):
            bad(at, "collides with a product definition")
        label(item["title"], at + " title")
        label(item.get("description"), at + " description")
        p = item["payload"]
        if item["kind"] == "form":
            if not p.get("fields") and not p.get("actionKey"):
                bad(at, "a form needs at least one field")
            label(p.get("title"), at + " payload.title")
            for f in p.get("fields", []):
                label(f.get("label"), f"{at} field {f.get('name')}")
        elif item["kind"] == "page":
            if p.get("route") != item["key"]:
                bad(at, "route is not the key")
            for region in p.get("regions", {}).values():
                for c in region:
                    for b in c.get("inputs", {}).get("blocks", []):
                        if "text" in b:
                            label(b["text"], f"{at} block {b.get('type')}")
        elif item["kind"] == "menu":
            for i in p["items"]:
                where = f"{at} menu item {i.get('key')}"
                if set(i) - {"key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers", "activeArea", "hidden"}:
                    bad(where, "has a property a menu item does not have")
                if not KEY.match(i.get("key", "")) or i["key"] in product_menu_keys:
                    bad(where, "key is not valid or collides with a product menu item")
                if i.get("parent") and i["parent"] not in product_menu_keys:
                    bad(where, f"parent {i['parent']} is not a product menu item")
                if i.get("kind") != "link" or sum(t in i for t in ("page", "form", "url")) != 1:
                    bad(where, "a link points at exactly one of page, form or url")
                if not (isinstance(i.get("order"), int) and 0 <= i["order"] <= 100000):
                    bad(where, "order is 0 to 100000")
                if i.get("icon") and not ICON.match(i["icon"]):
                    bad(where, "icon is not a Bootstrap icon name")
                if not rule_ok(i.get("rule")):
                    bad(where, "rule is not a valid sidebar rule")
                label(i.get("title"), where + " title")
        elif item["kind"] == "permission-set":
            module = p.get("module", "")
            declared = set()
            for perm in p["permissions"]:
                if not PERMISSION.match(perm["name"]) or not perm["name"].startswith(module + "."):
                    bad(at, f"permission {perm['name']} is not named {module}.Action")
                if perm["name"] in product_permissions:
                    bad(at, f"permission {perm['name']} collides with a product permission")
                declared.add(perm["name"])
                label(perm.get("title"), f"{at} permission {perm['name']}")
            for role in p.get("roles", []):
                if not ROLE.match(role["name"]) or not role["name"].startswith(module + "."):
                    bad(at, f"role {role['name']} is not named {module}.Role")
                label(role.get("title"), f"{at} role {role['name']}")
            for grant in p.get("grants", []):
                if grant["permission"] not in declared or not grant.get("roles"):
                    bad(at, "a grant names a declared permission and one or more roles")
        else:
            bad(at, "a kind this rehearsal does not use")

# the steps belong together: step 2 changes what step 1 shipped, step 3 puts it back
s1, s2, s3 = steps.get("step1", {}), steps.get("step2", {}), steps.get("step3", {})
if set(s1) != {("form", "rehearsal-767-note"), ("page", "rehearsal-767")}:
    bad("step1", "ships the form and the page only")
if set(s2) != set(s1) | {("menu", "rehearsal-767-menu"), ("permission-set", "rehearsal-767")}:
    bad("step2", "ships the form, the page, the menu and the permission set")
for k in s1:
    if s2.get(k, {}).get("contentHash") == s1[k]["contentHash"]:
        bad("step2", f"{k} is unchanged, so the package would not upgrade it")
form1 = s1.get(("form", "rehearsal-767-note"), {}).get("payload", {})
form3 = s3.get(("form", "rehearsal-767-note"), {}).get("payload", {})
if form3 != form1:
    bad("step3", "the form is not back to its step 1 content")
page1 = s1.get(("page", "rehearsal-767"), {}).get("payload", {})
page3 = s3.get(("page", "rehearsal-767"), {}).get("payload", {})
heading = lambda pg: pg.get("regions", {}).get("content", [{}])[0].get("inputs", {}).get("blocks", [{}])[0]
if not page3 or heading(page3) != heading(page1):
    bad("step3", "the page heading is not back to its step 1 text")
if s3.get(("page", "rehearsal-767"), {}).get("contentHash") == s2.get(("page", "rehearsal-767"), {}).get("contentHash"):
    bad("step3", "the page is unchanged against step 2, so the package would not upgrade it")
menu3 = s3.get(("menu", "rehearsal-767-menu"), {}).get("payload", {}).get("items", [{}])
if len(menu3) != 1 or not menu3[0].get("rule", "").startswith("Flag:"):
    bad("step3", "the menu item is hidden by a Flag rule that no setting turns on")

for p in problems:
    print("PROBLEM", p)
print("all checks passed" if not problems else f"{len(problems)} problem(s)")
sys.exit(1 if problems else 0)

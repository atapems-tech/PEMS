"""SCRUM-1202: writes the definitions of the generic definition editor (page, forms, actions). Run from the repo root, after make_designers.py (it extends designer-set-value)."""
import json, os, sys

ROOT = os.path.join("PEMS.Persistence", "Definitions", "System")
T = lambda en, fa: {"en": en, "fa": fa}
REF = "{{params.ref|url}}"
PTR = "{{params.pointer|url}}"


def write(kind, key, title, payload, description=None):
    doc = {"kind": kind, "key": key, "appKey": "core", "version": 1, "title": title, "description": description or title, "payload": payload}
    path = os.path.join(ROOT, kind, "core", key + ".json")
    with open(path, "w", encoding="utf-8", newline="\r\n") as f:
        f.write(json.dumps(doc, ensure_ascii=False, indent=2) + "\n")
    print("wrote", path)


def read_payload(kind, key):
    with open(os.path.join(ROOT, kind, "core", key + ".json"), encoding="utf-8") as f:
        return json.load(f)


def hidden(name, en, fa):
    return {"name": name, "label": T(en, fa), "kind": "text", "hidden": True, "maxLength": 300}


def col(key, en, fa, width=140, type_=None):
    c = {"key": key, "header": T(en, fa), "width": width}
    if type_:
        c["type"] = type_
    return c


def actions(*items, width=220):
    return {"key": "_actions", "header": T("Actions", "عملیات"), "type": "actions", "width": width, "sortable": False, "filterable": False, "actions": list(items)}


OPEN = {"key": "open", "label": T("Open", "باز کردن"), "url": "{raw.openUrl}", "method": "get", "showWhen": "row.openUrl != ''", "icon": "bi-box-arrow-in-down-right"}
EDIT = {"key": "edit", "label": T("Edit", "ویرایش"), "url": "{raw.editUrl}", "method": "get", "showWhen": "row.editUrl != ''"}
EDITOR_AT = "/p/definition-editor?ref={ref}&pointer={back}"
EDITOR_TOP = "/p/definition-editor?ref={id}&pointer=%2F"


def heading(id_, en, fa, help_en, help_fa):
    return {"id": id_, "component": "content-blocks", "options": {"id": id_, "blocks": [
        {"type": "heading", "level": 2, "text": T(en, fa)}, {"type": "text", "text": T(help_en, help_fa)}]}}


def grid(id_, url, id_field, columns, empty_en, empty_fa, height=None):
    o = {"id": id_, "url": url, "idField": id_field, "columns": columns, "selectable": False, "texts": {"empty": T(empty_en, empty_fa)}}
    if height:
        o["height"] = height
    return {"id": id_, "component": "data-grid", "options": o}


def button(id_, en, fa, href, tone="neutral"):
    return {"id": id_, "component": "button", "options": {"label": T(en, fa), "tone": tone, "href": href}}


def action_button(id_, action, en, fa, tone, confirm=None):
    o = {"action": action, "label": T(en, fa), "tone": tone, "values": {"id": "{{params.ref}}"}}
    if confirm:
        o["confirm"] = confirm
    return {"id": id_, "component": "action-button", "options": o}


# ---------------------------------------------------------------- the page
filters = f"f.ref=eq:{REF}&f.pointer=eq:{PTR}"
page = {
    "layout": "detail-page",
    "route": "definition-editor",
    "permission": "Definitions.View",
    "regions": {
        "header": [
            action_button("validate", "definition-editor-validate", "Validate", "اعتبارسنجی", "neutral"),
            action_button("publish", "definition-editor-publish", "Publish", "انتشار", "primary", T("Publish the draft?", "پیش‌نویس منتشر شود؟")),
            action_button("discard", "definition-editor-discard", "Discard draft", "حذف پیش‌نویس", "danger", T("Discard the draft?", "پیش‌نویس حذف شود؟")),
            action_button("reset", "definition-reset-shipped", "Reset to shipped", "بازگشت به نسخه عرضه‌شده", "warning",
                          T("Replace your changes with the version the product ships?", "تغییرات شما با نسخه عرضه‌شده محصول جایگزین شود؟")),
            button("json", "Edit as JSON", "ویرایش JSON", f"/f/definition-edit-json?ref={REF}"),
            button("top", "Top level", "سطح بالا", f"/p/definition-editor?ref={REF}&pointer=%2F"),
            button("history", "History and diff", "تاریخچه و تفاوت", f"/p/definition-history?ref={REF}"),
            button("details", "Details and usages", "جزئیات و محل استفاده", f"/p/definition-details?id={REF}"),
        ],
        "content": [
            heading("parts-title", "Parts at this pointer", "بخش‌ها در این نشانی",
                    "Open a part to go down into it; edit a part to change it in the draft. Texts are edited in English and Persian side by side.",
                    "برای رفتن به درون یک بخش آن را باز کنید و برای تغییر آن در پیش‌نویس، ویرایش کنید. متن‌ها به انگلیسی و فارسی کنار هم ویرایش می‌شوند."),
            grid("definition-editor-parts", f"/d/definition-payload-grid?{filters}", "rowId", [
                col("index", "Part", "بخش", 160),
                col("type", "Type", "نوع", 100, "badge"),
                col("en", "English", "انگلیسی", 220),
                col("fa", "Persian", "فارسی", 220),
                col("summary", "Value", "مقدار", 260),
                col("problem", "Problem", "مشکل", 240),
                actions(OPEN, EDIT,
                        {"key": "up", "label": T("Up", "بالا"), "url": "/a/designer-move-up", "method": "post", "icon": "bi-arrow-up"},
                        {"key": "down", "label": T("Down", "پایین"), "url": "/a/designer-move-down", "method": "post", "icon": "bi-arrow-down"},
                        {"key": "remove", "label": T("Remove", "حذف"), "url": "/a/designer-remove-row", "method": "post", "tone": "danger",
                         "confirm": T("Remove this part from the draft?", "این بخش از پیش‌نویس حذف شود؟")}, width=260),
            ], "Nothing at this pointer", "در این نشانی چیزی نیست"),
            heading("schema-title", "Properties this part can have", "ویژگی‌هایی که این بخش می‌تواند داشته باشد",
                    "From the schema of the kind or the component, and from the other definitions of the same kind. Edit a missing property to add it.",
                    "از طرح نوع تعریف یا مؤلفه، و از تعریف‌های دیگر همین نوع. برای افزودن ویژگی موجودنبودن، آن را ویرایش کنید."),
            grid("definition-editor-schema", f"/d/definition-schema-grid?{filters}", "rowId", [
                col("name", "Property", "ویژگی", 180),
                col("type", "Type", "نوع", 100, "badge"),
                col("required", "Required", "الزامی", 90, "bool"),
                col("present", "Present", "موجود", 90, "bool"),
                col("seen", "Seen in", "دیده‌شده در", 90, "number"),
                col("examples", "Examples", "نمونه‌ها", 240),
                col("description", "Description", "توضیح", 280),
                col("source", "Source", "منبع", 110),
                actions(EDIT, width=120),
            ], "No known properties here", "ویژگی شناخته‌شده‌ای اینجا نیست"),
            heading("problems-title", "Problems of the draft", "مشکلات پیش‌نویس",
                    "What validation finds, by pointer. Publishing is refused while there are problems.",
                    "آنچه اعتبارسنجی پیدا می‌کند، به تفکیک نشانی. تا مشکلی هست، انتشار پذیرفته نمی‌شود."),
            grid("definition-editor-problems", f"/d/definition-problems-grid?f.ref=eq:{REF}", "rowId", [
                col("pointer", "Pointer", "نشانی", 240),
                col("code", "Code", "کد", 140, "badge"),
                col("message", "Message", "پیام", 420),
                actions(OPEN, EDIT, width=160),
            ], "No problems", "مشکلی نیست"),
            heading("upstream-title", "Difference from the shipped version", "تفاوت با نسخه عرضه‌شده",
                    "Only for definitions the product ships: what your published version changed, and whether a newer version was shipped.",
                    "فقط برای تعریف‌هایی که محصول عرضه می‌کند: آنچه نسخه منتشرشده شما تغییر داده و اینکه نسخه تازه‌تری عرضه شده یا نه."),
            grid("definition-editor-upstream", f"/d/definition-upstream-grid?f.ref=eq:{REF}", "rowId", [
                col("pointer", "Pointer", "نشانی", 240),
                col("change", "Change", "تغییر", 110, "badge"),
                col("published", "Published", "منتشرشده", 280),
                col("shipped", "Shipped", "عرضه‌شده", 280),
                col("upstreamChanged", "Newer shipped", "عرضه تازه‌تر", 110, "bool"),
                actions(OPEN, width=120),
            ], "Same as shipped, or not shipped by the product", "همانند نسخه عرضه‌شده، یا عرضه‌نشده توسط محصول"),
        ],
    },
}
write("page", "definition-editor", T("Definition editor", "ویرایشگر تعریف"), page,
      T("Edit any definition part by part: schema, problems, English and Persian side by side, publish and reset to shipped",
        "ویرایش هر تعریف بخش به بخش: طرح، مشکلات، انگلیسی و فارسی کنار هم، انتشار و بازگشت به نسخه عرضه‌شده"))

# ---------------------------------------------------------------- forms
save_draft_form = read_payload("form", "definition-save-draft")["payload"]
payload_field = next(f for f in save_draft_form["fields"] if f["name"] == "payload")
summary_field = next((f for f in save_draft_form["fields"] if f["name"] == "changeSummary"), None)

write("form", "definition-edit-json", T("Edit a definition as JSON", "ویرایش JSON تعریف"), {
    "id": "definition-edit-json",
    "title": T("Edit a definition as JSON", "ویرایش JSON تعریف"),
    "submitLabel": T("Save the draft", "ذخیره پیش‌نویس"),
    "actionKey": "definition-edit-json",
    "permission": "Definitions.Edit",
    "columns": 2,
    "warnOnLeave": True,
    "load": {"model": "Definition", "action": "Draft", "args": {"reference": "param:ref"}},
    "fields": [
        hidden("ref", "Definition", "تعریف"), hidden("kind", "Kind", "نوع"), hidden("key", "Key", "کلید"), hidden("appKey", "App", "برنامه"),
        dict(payload_field, label=T("Payload (JSON)", "محتوا (JSON)"), span=2),
        summary_field or {"name": "changeSummary", "label": T("What changed", "چه تغییری"), "kind": "text", "maxLength": 500, "span": 2},
    ],
})

write("form", "designer-set-text", T("Set a text in English and Persian", "تنظیم متن به انگلیسی و فارسی"), {
    "id": "designer-set-text",
    "title": T("Set a text in English and Persian", "تنظیم متن به انگلیسی و فارسی"),
    "submitLabel": T("Set", "تنظیم"),
    "actionKey": "designer-set-text",
    "permission": "Definitions.Edit",
    "columns": 2,
    "warnOnLeave": True,
    "load": {"model": "Designer", "action": "Value", "args": {"reference": "param:ref", "pointer": "param:pointer"}},
    "fields": [
        hidden("ref", "Definition", "تعریف"), hidden("pointer", "Pointer", "نشانی"), hidden("back", "Back to", "بازگشت به"),
        {"name": "textEn", "label": T("English", "انگلیسی"), "kind": "textArea", "required": True, "maxLength": 4000,
         "messages": {"required": T("English is required.", "متن انگلیسی الزامی است.")}},
        {"name": "textFa", "label": T("Persian", "فارسی"), "kind": "textArea", "required": True, "maxLength": 4000,
         "messages": {"required": T("Persian is required.", "متن فارسی الزامی است.")}},
    ],
})

write("form", "designer-set-scalar", T("Set a single value", "تنظیم یک مقدار"), {
    "id": "designer-set-scalar",
    "title": T("Set a single value", "تنظیم یک مقدار"),
    "submitLabel": T("Set", "تنظیم"),
    "actionKey": "designer-set-scalar",
    "permission": "Definitions.Edit",
    "columns": 2,
    "warnOnLeave": True,
    "load": {"model": "Designer", "action": "Value", "args": {"reference": "param:ref", "pointer": "param:pointer"}},
    "fields": [
        hidden("ref", "Definition", "تعریف"), hidden("pointer", "Pointer", "نشانی"), hidden("back", "Back to", "بازگشت به"),
        {"name": "type", "label": T("Type", "نوع"), "kind": "select", "required": True, "options": [
            {"value": "text", "label": T("Text", "متن")},
            {"value": "number", "label": T("Number", "عدد")},
            {"value": "yes-no", "label": T("Yes or no", "بله یا خیر")},
            {"value": "empty", "label": T("Empty (remove)", "خالی (حذف)")}],
         "messages": {"required": T("Type is required.", "نوع الزامی است.")}},
        {"name": "text", "label": T("Value", "مقدار"), "kind": "text", "maxLength": 4000,
         "placeholder": T("A number uses digits and a dot; yes or no is true or false", "عدد با رقم و نقطه؛ بله یا خیر با true یا false")},
    ],
})

# designer-set-value: preloaded, and back to the editor
form = read_payload("form", "designer-set-value")
p = form["payload"]
p["load"] = {"model": "Designer", "action": "Value", "args": {"reference": "param:ref", "pointer": "param:pointer"}}
if not any(f["name"] == "back" for f in p["fields"]):
    p["fields"].insert(2, dict(hidden("back", "Back to", "بازگشت به"), default="/"))
ordered = {k: p[k] for k in p if k != "fields"}
ordered["fields"] = p["fields"]
form["payload"] = ordered
write("form", "designer-set-value", form["title"], form["payload"], form["description"])

# ---------------------------------------------------------------- actions
def op_action(key, title, success, model, action, args, redirect):
    write("action", key, title, {"kind": "handler", "handler": "operation.invoke", "success": success, "redirect": redirect,
                                 "parameters": {"model": model, "action": action, "args": dict(args, actor="context:userName")}})


by_ref = {"reference": "field:id"}
op_action("definition-editor-validate", T("Validate the draft (editor)", "اعتبارسنجی پیش‌نویس (ویرایشگر)"), T("The draft is valid.", "پیش‌نویس معتبر است."),
          "Definition", "Validate", by_ref, EDITOR_TOP)
op_action("definition-editor-publish", T("Publish the draft (editor)", "انتشار پیش‌نویس (ویرایشگر)"), T("The draft was published.", "پیش‌نویس منتشر شد."),
          "Definition", "Publish", by_ref, EDITOR_TOP)
op_action("definition-editor-discard", T("Discard the draft (editor)", "حذف پیش‌نویس (ویرایشگر)"), T("The draft was discarded.", "پیش‌نویس حذف شد."),
          "Definition", "DiscardDraft", by_ref, EDITOR_TOP)
op_action("definition-reset-shipped", T("Reset to the shipped version", "بازگشت به نسخه عرضه‌شده"),
          T("The definition was reset to the shipped version.", "تعریف به نسخه عرضه‌شده بازگشت."), "Definition", "ResetToShipped", by_ref, EDITOR_TOP)
op_action("definition-edit-json", T("Save the JSON draft", "ذخیره JSON پیش‌نویس"), T("The draft was saved.", "پیش‌نویس ذخیره شد."),
          "Definition", "SaveDraft", {"kind": "field:kind", "key": "field:key", "appKey": "field:appKey", "payloadJson": "field:payload", "changeSummary": "field:changeSummary"},
          "/p/definition-editor?ref={ref}&pointer=%2F")
op_action("designer-set-text", T("Set a text in English and Persian", "تنظیم متن به انگلیسی و فارسی"), T("The text was set in the draft.", "متن در پیش‌نویس تنظیم شد."),
          "Designer", "SetText", {"reference": "field:ref", "pointer": "field:pointer", "textEn": "field:textEn", "textFa": "field:textFa"}, EDITOR_AT)
op_action("designer-set-scalar", T("Set a single value", "تنظیم یک مقدار"), T("The value was set in the draft.", "مقدار در پیش‌نویس تنظیم شد."),
          "Designer", "SetScalar", {"reference": "field:ref", "pointer": "field:pointer", "value": "field:text", "type": "field:type"}, EDITOR_AT)

a = read_payload("action", "designer-set-value")
a["payload"]["redirect"] = EDITOR_AT
write("action", "designer-set-value", a["title"], a["payload"], a["description"])

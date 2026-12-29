using System.Text.Json.Nodes;

namespace PEMS.UI.Manifest;

/// <summary>
/// One small valid options JSON per component key: shown by the component catalog (#326) and used by tests to prove that the generated
/// schema accepts real input and that the component renders from it. Sample texts are data, not component text.
/// </summary>
public static class ComponentSamples
{
    private static readonly Dictionary<string, string> Json = new(StringComparer.OrdinalIgnoreCase)
    {
        ["button"] = """{"label":{"en":"Save","fa":"ذخیره"},"tone":"primary"}""",
        ["badge"] = """{"label":{"en":"Active","fa":"فعال"},"tone":"success"}""",
        ["skeleton"] = """{"lines":3}""",
        ["file-preview"] = """{"src":"/Files/Preview/1","title":{"en":"Drawing.pdf","fa":"Drawing.pdf"}}""",
        ["field"] = """{"descriptor":{"name":"tag","label":{"en":"Tag","fa":"تگ"}},"value":"PT-0001"}""",
        ["table"] = """{"view":{"id":"items","title":{"en":"Items","fa":"موارد"},"columns":[{"key":"tag","header":{"en":"Tag","fa":"تگ"}}]},"rows":[]}""",
        ["form-section"] = """{"options":{"title":{"en":"General","fa":"عمومی"},"fields":[{"name":"tag","label":{"en":"Tag","fa":"تگ"}}]}}""",
        ["alert"] = """{"title":{"en":"Could not save","fa":"ذخیره نشد"},"tone":"danger"}""",
        ["drawer"] = """{"id":"d1","title":{"en":"Filters","fa":"فیلترها"},"closeLabel":{"en":"Close","fa":"بستن"},"side":"end"}""",
        ["breadcrumb"] =
            """{"label":{"en":"Path","fa":"مسیر"},"items":[{"label":{"en":"Home","fa":"خانه"},"href":"/"},"""
            + """{"label":{"en":"Orders","fa":"سفارش‌ها"}}]}""",
        ["stepper"] =
            """{"label":{"en":"Stages","fa":"مراحل"},"steps":[{"label":{"en":"Draft","fa":"پیش‌نویس"},"state":"done"},"""
            + """{"label":{"en":"Review","fa":"بررسی"},"state":"current"},{"label":{"en":"Approved","fa":"تأیید"}}]}""",
        ["menu"] = """{"label":{"en":"Actions","fa":"عملیات"},"items":[{"label":{"en":"Edit","fa":"ویرایش"},"href":"/x/edit"}]}""",
        ["side-panel-nav"] = """
            {"id":"folders","label":{"en":"Folders","fa":"پوشه‌ها"},"search":{"en":"Search a folder","fa":"جست‌وجوی پوشه"},
            "items":[{"label":{"en":"Inbox","fa":"دریافتی"},"href":"/l","count":12,"active":true,"flagIcon":"bi-circle-fill",
            "flagLabel":{"en":"Something new","fa":"چیز تازه"}}]}
            """,
        ["card"] = """{"css":"shadow-sm"}""",
        ["script-templates"] = """{"set":"layout"}""",
        ["kpi-tile"] = """{"label":"Open","icon":"bi-tools","iconClass":"bg-icon-green","value":"12"}""",
        ["image"] =
            """{"src":"/Files/Image/photo.png","alt":{"en":"Photo","fa":"عکس"},"css":"rounded-circle","size":120,"empty":{"en":"No photo","fa":"بدون عکس"}}""",
        ["signature-pad"] = """
            {"id":"signature","action":"profile-signature-save","clearLabel":{"en":"Clear","fa":"پاک کردن"},"saveLabel":{"en":"Save","fa":"ذخیره"},
            "emptyText":{"en":"Draw first.","fa":"اول امضا کنید."},"savedText":{"en":"Saved.","fa":"ذخیره شد."},
            "errorText":{"en":"Not saved.","fa":"ذخیره نشد."},"hint":{"en":"Draw in the box.","fa":"در کادر امضا کنید."},
            "currentUrl":"/Files/Image/signature.png","currentLabel":{"en":"Current signature","fa":"امضای فعلی"}}
            """,
        ["chat-panel"] = """{"id":"chat","historySource":"chat-history-grid","askAction":"chat-ask","clearAction":"chat-clear"}""",
        ["status-panel"] = """
            {"variants":[{"codes":[404],"icon":"bi-compass","title":{"en":"Page not found","fa":"صفحه پیدا نشد"},
            "text":{"en":"The page does not exist.","fa":"این صفحه وجود ندارد."}}],"fallback":{"icon":"bi-exclamation-triangle",
            "title":{"en":"Something went wrong","fa":"خطایی رخ داد"},"text":{"en":"Try again.","fa":"دوباره تلاش کنید."}}}
            """,
        ["checklist-card"] = """
            {"id":"closure-checklist","variant":"minimal","title":{"en":"Closure checklist","fa":"چک‌لیست بستن"},
            "items":[{"label":{"en":"Documents updated","fa":"مدارک به‌روز شد"},"done":true,"statusText":{"en":"Done","fa":"انجام شد"}},
            {"label":{"en":"Training completed","fa":"آموزش تکمیل شد"},"done":false,"statusText":{"en":"Pending","fa":"در انتظار"},
            "actionHref":"/f/example-done","actionLabel":{"en":"Mark done","fa":"ثبت انجام"}}]}
            """,
        ["calendar"] = """{"id":"maint-cal","variant":"minimal","title":{"en":"Maintenance calendar","fa":"تقویم نگهداری و تعمیرات"},"year":2026,"month":12,"events":[{"date":"2026-12-15","title":{"en":"PM-101 Pump A","fa":"PM-101 پمپ A"},"href":"/p/example?id=1","tone":"warning"}]}""",
        ["notification-list"] = """{"source":"/x/notification-dropdown","viewAllUrl":"/p/notifications"}""",
        ["sidebar"] = """
            {"items":[{"key":"home","kind":"link","title":"Dashboard","icon":"bi-speedometer2","href":"/p/home","active":true},
            {"key":"sec.cmms","kind":"section","title":"CMMS","icon":"bi-tools","children":[{"key":"cmms.sub.planning","kind":"subheading","title":"Planning",
            "children":[{"key":"cmms.plan","kind":"link","title":"Plans","icon":"bi-calendar-check","href":"/p/maintenance-plans"}]},
            {"key":"cmms.workorder","kind":"link","title":"Work orders","icon":"bi-clipboard-check","href":"/p/work-orders","badge":"workorders.open",
            "badgeTone":"danger"}]}]}
            """,
        ["context-button"] = """{"contextKey":"example"}""",
        ["context-drawer"] = """{"contextUrl":"/x/context","articleUrl":"/p/article?code={code}","indexUrl":"/p/index"}""",
        ["pems-org-chart"] = """
            {"backUrl":"/p/shops","legend":[{"kind":"Group","label":{"en":"Shop","fa":"کارگاه"}},{"kind":"Team","label":{"en":"Team","fa":"تیم"}}],
            "tree":{"url":"/x/shop-tree","first":"shop","filter":{"url":"/x/shop-kinds","parameter":"kindId"},"levels":{
            "shop":{"id":"shopId","title":"name","badge":"{city}","kind":"Group","lists":{"teams":"team"}},
            "team":{"id":"teamId","title":"name","subtitle":"lead","badge":{"en":"{size} posts","fa":"{size} سمت"},"kind":"Team","kindField":"nodeKind",
            "itemUrl":"/p/team?id={teamId}","lists":{"children":"team","posts":"post"}},
            "post":{"id":"postId","title":"title","subtitle":"holder","kind":"Position","vacant":"isVacant","active":"isActive"}}}}
            """,
        ["script-island"] = """
            {"id":"island","bootId":"island-boot","module":"/dist/dashboards/dashboards.js","styles":["/dist/dashboards/dashboards.css"],
            "values":{"dataUrl":"/Data"},"links":{"Reports":"/p/report-correspondence"},"i18n":{"Title":{"en":"Executive","fa":"مدیریتی"}},
            "note":{"en":"Loading","fa":"در حال بارگذاری"}}
            """,
        ["secret-reveal"] = """
            {"note":{"en":"Shown only once.","fa":"فقط یک بار نمایش داده می‌شود."},"items":[{"label":{"en":"Example","fa":"نمونه"},"value":"0000-0000"}],
            "download":"example.txt"}
            """,
        ["language-switch"] = """
            {"label":{"en":"Language","fa":"زبان"},"returnUrl":"/p/home","languages":[{"culture":"fa","text":"FA",
            "label":{"en":"Switch to Persian","fa":"تغییر زبان به فارسی"}},{"culture":"en","text":"EN",
            "label":{"en":"Switch to English","fa":"تغییر زبان به انگلیسی"}}]}
            """,
        ["icon-notes"] = """{"items":[{"icon":"bi-shield-check","title":{"en":"Checked","fa":"بررسی‌شده"},"text":{"en":"Every night","fa":"هر شب"}}]}""",
        ["security-key-form"] = """
            {"id":"key","nameLabel":{"en":"Name","fa":"نام"},"submitLabel":{"en":"Register","fa":"ثبت"},
            "failedText":{"en":"The registration failed.","fa":"ثبت ناموفق بود."}}
            """,
        ["chart"] = """{"spec":{"kind":"gauge","ariaLabel":"Completion","emptyText":"-","value":72.5,"unit":"%"}}""",
        ["date"] = """{"attributes":{"class":"form-control","type":"date","name":"due","value":"2026-11-05"}}""",
        ["button-frame"] = """{"tone":"primary","size":"sm"}""",
        ["dropdown-menu"] = """{"end":true}""",
        ["toast"] = """{"tone":"success"}""",
        ["input"] = """{"size":"sm"}""",
        ["icon"] = """{"name":"bi-gear","css":"me-1"}""",
        ["row"] = """{"gap":"2"}""",
        ["col"] = """{"span":"12","md":"6"}""",
        ["workflow-action-bar"] = """
            {"action":"/Permit/WorkflowAction","antiforgery":{"name":"__RequestVerificationToken","token":"t"},"fields":{"id":"12"},
            "actions":[{"actionType":"Approve","label":"Approve","tone":"success"},{"actionType":"Reject","label":"Reject","tone":"danger",
            "confirm":"Reject this item?","requireComment":true,"target":"Review"},{"actionType":"Return","label":"Return","tone":"warning","allowed":false,
            "deniedReason":"Not your stage"}],"commentLabel":{"en":"Comment","fa":"توضیح"},"none":{"en":"No action available","fa":"اقدامی در دسترس نیست"}}
            """,
        ["action-button"] = """
            {"action":"department-create","label":{"en":"Create","fa":"ایجاد"},"tone":"success","icon":"bi-plus-lg",
            "confirm":{"en":"Create it?","fa":"ایجاد شود؟"},"values":{"id":"12"},"returnUrl":"/Department","antiforgery":{"name":"__RequestVerificationToken",
            "token":"t"}}
            """,
        ["comments-thread"] = """
            {"id":"thread","comments":[{"author":"A. Rezaei","text":"Please attach the drawing.","when":"2026-11-10T09:30:00Z","status":"Answered",
            "statusTone":"success","actionLabel":"Reply","actionUrl":"/x/reply/1","replies":[{"author":"M. Karimi","text":"Attached.",
            "when":"2026-11-11T10:00:00Z"}]},{"author":"S. Hosseini","text":"Second question","when":"2026-11-12T08:00:00Z","status":"Open",
            "statusTone":"warning"}],"empty":{"en":"No comments yet","fa":"هنوز نظری نیست"}}
            """,
        ["workflow-history"] = """
            {"id":"wf-history","entries":[{"title":"Approved","detail":"Review → Approval","actor":"A. Rezaei","comment":"Looks good",
            "when":"2026-11-10T09:30:00Z","tone":"success"},{"title":"Returned","detail":"Review → Draft","actor":"M. Karimi","when":"2026-11-09T14:00:00Z",
            "tone":"warning"}],"empty":{"en":"No history yet","fa":"هنوز تاریخچه‌ای نیست"}}
            """,
        ["page-filters"] = """
            {"id":"filters","resetUrl":"/p/report","fields":[{"name":"projectId","label":{"en":"Project","fa":"پروژه"},"kind":"select","value":"2",
            "options":[{"value":"1","label":{"en":"Unit 1","fa":"واحد ۱"}},{"value":"2","label":{"en":"Unit 2","fa":"واحد ۲"}}]},
            {"name":"fromDate","label":{"en":"From","fa":"از"},"kind":"date","value":"2026-01-01"},{"name":"q","label":{"en":"Search","fa":"جستجو"},
            "kind":"text"}]}
            """,
        ["content-blocks"] = """
            {"id":"notes","blocks":[{"type":"heading","level":2,"text":{"en":"Notes","fa":"یادداشت‌ها"}},
            {"type":"text","text":{"en":"Plain text, always escaped.","fa":"متن ساده، همیشه امن."}},{"type":"alert","tone":"warning",
            "title":{"en":"Status","fa":"وضعیت"},"text":{"en":"Not installed.","fa":"نصب نشده."}},{"type":"list","items":[{"en":"First","fa":"اول"},
            {"en":"Second","fa":"دوم"}]},{"type":"link","href":"/more","text":{"en":"More","fa":"بیشتر"}},
            {"type":"divider"}]}
            """,
        ["matrix"] = """
            {"id":"fmea","rows":[{"key":"r1","label":"Pump"},{"key":"r2","label":"Valve"}],"columns":[{"key":"s","label":"Severity"},
            {"key":"o","label":"Occurrence"}],"cells":{"r1|s":{"value":"7","id":"11"},"r1|o":{"value":"3","id":"12"}},"cellType":"number",
            "actionUrl":"/a/fmea-cell"}
            """,
        ["state-bar"] = """
            {"id":"bar","trail":[{"label":{"en":"Shop","fa":"فروشگاه"},"href":"/l"}],"title":{"en":"Order","fa":"سفارش"},"marks":[{"label":{"en":"Draft: 2 changes","fa":"پیش‌نویس: ۲ تغییر"},"tone":"warning"}],
            "tabsLabel":{"en":"Parts","fa":"بخش‌ها"},"tabs":[{"label":{"en":"Fields","fa":"فیلدها"},"url":"/p/x?part=fields","icon":"bi-input-cursor-text",
            "key":"fields"},{"label":{"en":"List","fa":"فهرست"},"url":"/p/x?part=list","key":"list"}],"openTab":"fields",
            "links":[{"label":{"en":"Preview","fa":"پیش‌نمایش"},"url":"/x/preview","icon":"bi-eye"},{"label":{"en":"Publish","fa":"انتشار"},
            "url":"/f/x-publish","primary":true}],"more":[{"label":{"en":"History","fa":"تاریخچه"},"href":"/l"}],"buttons":[{"action":"x-check","label":{"en":"Check","fa":"بررسی"},"tone":"secondary","values":{"id":"1"}}],
            "notice":{"text":{"en":"Published.","fa":"منتشر شد."},"tone":"success","url":"/p/x","urlLabel":{"en":"Open the page","fa":"باز کردن صفحه"}}}
            """,
        ["side-panel"] = """
            {"id":"panel","title":{"en":"Properties","fa":"ویژگی‌ها"},"empty":{"en":"Choose a card to change it.","fa":"برای تغییر، یک کارت را انتخاب کنید."},
            "forms":["x-edit"],"refresh":["cards"],"stay":true}
            """,
        ["card-list"] = """
            {"id":"cards","label":{"en":"Fields","fa":"فیلدها"},"empty":{"en":"Nothing here yet.","fa":"هنوز چیزی نیست."},"moveUrl":"/a/x-move",
            "items":[{"key":"a","title":{"en":"Name","fa":"نام"},"subtitle":{"en":"Text","fa":"متن"},"icon":"bi-fonts","url":"/f/x-edit?item=a",
            "marks":[{"label":{"en":"New","fa":"تازه"},"tone":"info"}]},{"key":"b","title":{"en":"Amount","fa":"مبلغ"},"icon":"bi-123",
            "problem":{"en":"It has no Persian name.","fa":"نام فارسی ندارد."},"muted":true,"buttons":[{"label":{"en":"Remove","fa":"حذف"},
            "action":"x-remove","confirm":{"en":"Remove it?","fa":"حذف شود؟"}}]}]}
            """,
        ["step-diagram"] = """
            {"id":"steps","title":{"en":"Statuses and steps","fa":"وضعیت‌ها و گام‌ها"},"empty":{"en":"No status yet.","fa":"هنوز وضعیتی نیست."},
            "joinUrl":"/f/x-step?from={from}&to={to}","boxes":[{"key":"draft","label":"Draft","first":true,"tone":"primary","url":"/f/x-box?item=draft",
            "addUrl":"/f/x-next?after=draft"},{"key":"done","label":"Done","final":true,"note":"end"}],"steps":[{"key":"finish","from":["draft"],"to":"done",
            "label":"Finish","url":"/f/x-step?item=finish"},{"key":"reopen","from":["done"],"to":"draft","label":"Reopen"}]}
            """,
        ["layered-diagram"] = """
            {"id":"map","layers":[{"key":"financial","title":{"en":"Financial","fa":"مالی"}},{"key":"customer","title":{"en":"Customer","fa":"مشتری"}}],
            "nodes":[{"id":"1","layer":"financial","label":"Grow revenue","tone":"success"},{"id":"2","layer":"customer","label":"Keep customers"}],
            "links":[{"from":"2","to":"1"}]}
            """,
        ["record-view"] = """
            {"id":"record","fields":[{"key":"code","label":{"en":"Code","fa":"کد"},"mono":true},{"key":"name","label":{"en":"Name","fa":"نام"}},
            {"key":"isActive","label":{"en":"Active","fa":"فعال"},"type":"bool"},{"key":"created","label":{"en":"Created","fa":"ایجاد"},"type":"date"}],
            "values":{"code":"D-100","name":"Cooling water","isActive":"true","created":"2026-11-10"}}
            """,
        ["data-view"] = """
            {"id":"tasks-board","url":"/Tasks/Grid","view":"kanban","fields":{"id":"id","title":"title","subtitle":"owner","badge":"priority","date":"due",
            "group":"status"},"groups":[{"value":"Open","label":{"en":"Open","fa":"باز"},"tone":"primary"},
            {"value":"InProgress","label":{"en":"In progress","fa":"در حال انجام"},"tone":"warning"},{"value":"Done","label":{"en":"Done","fa":"انجام شد"},
            "tone":"success"}],"calendar":"jalali","weekStart":6,"itemUrl":"/Tasks/Details/{id}","moveUrl":"/Tasks/Move","pageSize":50,
            "texts":{"loading":{"en":"Loading","fa":"در حال بارگذاری"},"empty":{"en":"Nothing here","fa":"موردی نیست"},
            "error":{"en":"Could not load","fa":"بارگذاری نشد"},"more":{"en":"More","fa":"بیشتر"},"today":{"en":"Today","fa":"امروز"},
            "previous":{"en":"Previous","fa":"قبلی"},"next":{"en":"Next","fa":"بعدی"},"jalali":{"en":"Jalali","fa":"شمسی"},
            "gregorian":{"en":"Gregorian","fa":"میلادی"},"uncategorized":{"en":"Other","fa":"سایر"},"moreItems":{"en":"+{0} more","fa":"{0}+ مورد دیگر"}}}
            """,
        ["data-grid"] = """
            {"id":"items","url":"/Items/Grid","idField":"id","selectable":true,"viewsKey":"items","exportUrl":"/Items/Export","columns":[{"key":"code",
            "header":{"en":"Code","fa":"کد"},"type":"text","width":140,"pinned":"start"},{"key":"name","header":{"en":"Name","fa":"نام"},"width":220},
            {"key":"qty","header":{"en":"Quantity","fa":"تعداد"},"type":"number","width":110},{"key":"created","header":{"en":"Created","fa":"ایجاد"},
            "type":"date","width":130}],"bulkActions":[{"key":"close","label":{"en":"Close","fa":"بستن"},"url":"/Items/Close",
            "confirm":{"en":"Close the selected items?","fa":"موارد انتخابی بسته شوند؟"}}],"texts":{"search":{"en":"Search","fa":"جستجو"},
            "columns":{"en":"Columns","fa":"ستون‌ها"},"density":{"en":"Density","fa":"تراکم"},"compact":{"en":"Compact","fa":"فشرده"},
            "comfortable":{"en":"Comfortable","fa":"راحت"},"export":{"en":"Export","fa":"خروجی"},"views":{"en":"Views","fa":"نماها"},
            "saveView":{"en":"Save view","fa":"ذخیره نما"},"viewName":{"en":"View name","fa":"نام نما"},"loading":{"en":"Loading","fa":"در حال بارگذاری"},
            "empty":{"en":"No rows","fa":"ردیفی نیست"},"error":{"en":"Could not load","fa":"بارگذاری نشد"},"rows":{"en":"{0} rows","fa":"{0} ردیف"},
            "selected":{"en":"{0} selected","fa":"{0} انتخاب شد"},"selectAllMatching":{"en":"Select all {0}","fa":"انتخاب همه {0}"},
            "clearSelection":{"en":"Clear","fa":"پاک کردن"},"filter":{"en":"Filter","fa":"فیلتر"},"delete":{"en":"Delete","fa":"حذف"}}}
            """,
        ["content-card"] = """{"css":"mb-3"}""",
        ["form-frame"] = """{"css":"row g-2"}""",
        ["heading"] = """{"level":6,"css":"mb-3"}""",
        ["text"] = """{"css":"small text-muted"}""",
        ["link"] = """{"css":"link-primary"}""",
        ["bullet"] = """{"css":"small"}""",
        ["divider"] = """{"css":"my-3"}""",
        ["nav-link"] = """{"active":true,"sub":false,"css":"py-1"}""",
        ["tabs"] = """{"id":"t","items":[{"key":"a","label":{"en":"Overview","fa":"نمای کلی"}},{"key":"b","label":{"en":"Files","fa":"فایل‌ها"}}]}""",
        ["flex"] = """{"justify":"between","align":"center","wrap":true,"gap":"2","css":"mb-3"}""",
        ["form"] = """{"definition":{"id":"item","title":{"en":"Item","fa":"مورد"},"action":"/items","fields":[{"name":"tag","label":{"en":"Tag","fa":"تگ"}}]"""
            + ""","submitLabel":{"en":"Save","fa":"ذخیره"}}}"""
    };

    public static JsonNode? Get(string key) => Json.TryGetValue(key, out var j) ? JsonNode.Parse(j) : null;
}

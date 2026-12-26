// <generated-once> SCRUM-1245: moved from PEMS.Persistence/Definitions/System/{component,layout}/core; edit here from now on.
namespace PEMS.Application.Definitions;

public static partial class RegisteredDefinitions
{
    /// <summary>The registered component templates (a page names one as "template" or an instance as "def:{key}").</summary>
    private static readonly Entry[] Templates =
    [
        new("component", "entity-chart", """{"en":"Chart over a data source","fa":"نمودار روی منبع داده"}""", """{"en":"A bar, horizontal bar, line, donut or gauge chart whose numbers come from the rows of a grid data source, read with the permission of the source.","fa":"نمودار میله‌ای، خطی یا حلقه‌ای از ردیف‌های یک منبع داده."}""",
            """
            {
              "parameters": {
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The url of the grid data source: /d/{key}"
                },
                "labelField": {
                  "type": "string",
                  "description": "The row property of the labels (not for a gauge)"
                },
                "series": {
                  "type": "array",
                  "description": "The series: { field, name, color } (not for a gauge)"
                },
                "kind": {
                  "type": "string",
                  "default": "bar",
                  "description": "bar, hbar, line, donut or gauge"
                },
                "stacked": {
                  "type": "boolean",
                  "default": false
                },
                "top": {
                  "type": "number",
                  "description": "Only the first rows (1 to 200); every row when left out"
                },
                "sort": {
                  "type": "string",
                  "description": "Sort of the rows, e.g. -count"
                },
                "ariaLabel": {
                  "type": "text",
                  "required": true,
                  "description": "The accessible description of the chart"
                },
                "emptyText": {
                  "type": "text",
                  "description": "Shown when there are no rows"
                },
                "monthly": {
                  "type": "boolean",
                  "default": false,
                  "description": "Labels are yyyy-MM and show as month names (Jalali in Persian)"
                },
                "colors": {
                  "type": "object",
                  "description": "A colour per label: primary, secondary, tertiary, positive, negative, warning, neutral or accent"
                },
                "centerLabel": {
                  "type": "text",
                  "description": "The caption in the middle of a donut or under a gauge"
                },
                "othersLabel": {
                  "type": "text",
                  "description": "Rows past top fold into one bar with this label"
                },
                "valueField": {
                  "type": "string",
                  "description": "A gauge: the row property of its number (first row)"
                },
                "unit": {
                  "type": "string",
                  "description": "A gauge: the unit after the number (default %)"
                },
                "decimals": {
                  "type": "number",
                  "description": "A gauge: the fraction digits"
                }
              },
              "instances": [
                {
                  "id": "chart",
                  "component": "chart",
                  "bindings": {
                    "chart": {
                      "source": "${url}",
                      "labelField": "${labelField}",
                      "series": "${series}",
                      "kind": "${kind}",
                      "stacked": "${stacked}",
                      "top": "${top}",
                      "sort": "${sort}",
                      "ariaLabel": "${ariaLabel}",
                      "emptyText": "${emptyText}",
                      "monthly": "${monthly}",
                      "colors": "${colors}",
                      "centerLabel": "${centerLabel}",
                      "othersLabel": "${othersLabel}",
                      "valueField": "${valueField}",
                      "unit": "${unit}",
                      "decimals": "${decimals}"
                    }
                  }
                }
              ]
            }
            """),
        new("component", "entity-dashboard", """{"en":"Dashboard of numbers","fa":"داشبورد اعداد"}""", """{"en":"KPI tiles whose numbers come from one row of a grid data source (a statistics row), read with the permission of the source.","fa":"کاشی‌های شاخص که عددهایشان از یک ردیف منبع داده می‌آید."}""",
            """
            {
              "parameters": {
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The url of the grid data source that holds the statistics row: /d/{key}"
                },
                "idField": {
                  "type": "string",
                  "required": true,
                  "description": "The row property that holds the id"
                },
                "rowId": {
                  "type": "string",
                  "required": true,
                  "description": "The id of the statistics row (usually 1)"
                },
                "tiles": {
                  "type": "array",
                  "required": true,
                  "description": "The tiles: { key (row property), label, icon, iconClass, tone, href }"
                },
                "variant": {
                  "type": "string",
                  "required": false,
                  "description": "Optional Typed Baseline look variant for the KPI tiles (e.g. minimal)"
                }
              },
              "regions": {
                "kpis": [
                  {
                    "id": "tile",
                    "each": "${tiles}",
                    "as": "tile",
                    "component": "kpi-tile",
                    "settings": {
                      "iconClass": "${tile.iconClass}",
                      "tone": "${tile.tone}",
                      "variant": "${variant}"
                    },
                    "inputs": {
                      "label": "${tile.label}",
                      "icon": "${tile.icon}",
                      "href": "${tile.href}"
                    },
                    "bindings": {
                      "record": {
                        "source": "${url}",
                        "idField": "${idField}",
                        "id": "${rowId}",
                        "map": {
                          "value": "${tile.key}"
                        }
                      }
                    }
                  }
                ]
              }
            }
            """),
        new("component", "entity-details", """{"en":"Details page of a record","fa":"صفحه جزئیات رکورد"}""", """{"en":"The read-only fields of one record, read through a grid data source for the id of the request (params.id).","fa":"فیلدهای فقط‌خواندنی یک رکورد از منبع داده جدولی برای شناسه درخواست (params.id)."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true,
                  "description": "The id of the record view"
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The url of the grid data source that holds the record: /d/{key}"
                },
                "idField": {
                  "type": "string",
                  "required": true,
                  "description": "The row property that holds the record id"
                },
                "fields": {
                  "type": "array",
                  "required": true,
                  "description": "The fields shown (key, label, type, wide, mono)"
                },
                "backUrl": {
                  "type": "string",
                  "description": "Where the back button goes; none without it"
                },
                "backLabel": {
                  "type": "text",
                  "description": "The label of the back button"
                },
                "editUrl": {
                  "type": "string",
                  "description": "Where the edit button goes (the id is added as /{id}); none without it"
                },
                "editHref": {
                  "type": "string",
                  "description": "SCRUM-1260: the whole address of the edit button, with the id where it belongs, for example /m/x/{{params.id|url}}/edit; used instead of editUrl"
                },
                "editLabel": {
                  "type": "text",
                  "description": "The label of the edit button"
                },
                "editPermission": {
                  "type": "string",
                  "description": "SCRUM-1270: the permission the edit button needs (the write permission of the save it leads to); shown to everyone who sees the page without it"
                },
                "related": {
                  "type": "array",
                  "description": "Child tables under the record (id, title, url, idField, columns); the url filters a grid data source by the record id, for example /d/children?f.parentId={{params.id|url}}"
                },
                "workflowUrl": {
                  "type": "string",
                  "description": "SCRUM-1264: the workflow data source of the record with its id (/d/m.x.workflow?f.id={{params.id|url}}); with it the page shows the statuses, the transition buttons and the history"
                },
                "workflowAction": {
                  "type": "string",
                  "description": "SCRUM-1264: the action the transition buttons post to (/a/m.x.transition); without it no buttons are shown"
                }
              },
              "regions": {
                "content": [
                  {
                    "id": "record",
                    "component": "record-view",
                    "inputs": {
                      "id": "${id}",
                      "fields": "${fields}"
                    },
                    "bindings": {
                      "record": {
                        "source": "${url}",
                        "idField": "${idField}",
                        "id": "{{params.id}}"
                      }
                    }
                  },
                  {
                    "id": "workflow",
                    "if": "${workflowUrl}",
                    "component": "def:entity-workflow",
                    "inputs": {
                      "id": "${id}-workflow",
                      "url": "${workflowUrl}",
                      "action": "${workflowAction}",
                      "history": true
                    }
                  },
                  {
                    "id": "related",
                    "each": "${related}",
                    "as": "rel",
                    "component": "def:related-table",
                    "inputs": {
                      "id": "${rel.id}",
                      "title": "${rel.title}",
                      "url": "${rel.url}",
                      "idField": "${rel.idField}",
                      "columns": "${rel.columns}"
                    }
                  }
                ],
                "header": [
                  {
                    "id": "back",
                    "if": "${backUrl}",
                    "component": "button",
                    "settings": {
                      "tone": "neutral"
                    },
                    "inputs": {
                      "label": "${backLabel}",
                      "href": "${backUrl}"
                    }
                  },
                  {
                    "id": "edit",
                    "if": "${editUrl}",
                    "permission": "${editPermission}",
                    "component": "button",
                    "settings": {
                      "tone": "primary"
                    },
                    "inputs": {
                      "label": "${editLabel}",
                      "href": "${editUrl}/{{params.id|url}}"
                    }
                  },
                  {
                    "id": "edit-at",
                    "if": "${editHref}",
                    "permission": "${editPermission}",
                    "component": "button",
                    "settings": {
                      "tone": "primary"
                    },
                    "inputs": {
                      "label": "${editLabel}",
                      "href": "${editHref}"
                    }
                  }
                ]
              }
            }
            """),
        new("component", "entity-file-preview", """{"en":"File preview of a record","fa":"پیش‌نمایش فایل رکورد"}""", """{"en":"The preview of a file whose same-site preview url is a property of a data source row (permission-checked). PDF, images and text show inline.","fa":"پیش‌نمایش فایلی که نشانی آن ویژگی یک ردیف است."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The grid data source: /d/{key}"
                },
                "idField": {
                  "type": "string",
                  "required": true
                },
                "srcField": {
                  "type": "string",
                  "required": true,
                  "description": "The row property that holds the preview url (/Files/Preview/12)"
                },
                "titleField": {
                  "type": "string",
                  "description": "The row property that holds the file name"
                },
                "annotationsUrl": {
                  "type": "string",
                  "description": "SCRUM-775: the data source of the pins of the file, a /d/{key} url filtered to the file; with it (or saveUrl) the preview gets a page bar and pins"
                },
                "saveUrl": {
                  "type": "string",
                  "description": "SCRUM-775: the stored action that saves a pin { id, fileId, page, x, y, note } (/a/{action}); it applies the record permission. Without it the pins are read only"
                },
                "deleteUrl": {
                  "type": "string",
                  "description": "SCRUM-775: the stored action that deletes a pin { id }"
                }
              },
              "instances": [
                {
                  "id": "file",
                  "component": "file-preview",
                  "inputs": {
                    "id": "${id}",
                    "annotationsUrl": "${annotationsUrl}",
                    "saveUrl": "${saveUrl}",
                    "deleteUrl": "${deleteUrl}"
                  },
                  "bindings": {
                    "record": {
                      "source": "${url}",
                      "idField": "${idField}",
                      "id": "{{params.id}}",
                      "map": {
                        "src": "${srcField}",
                        "title": "${titleField}",
                        "fileId": "${idField}"
                      }
                    }
                  }
                }
              ]
            }
            """),
        new("component", "entity-layered-diagram", """{"en":"Layered diagram over data sources","fa":"نمودار لایه‌ای روی منابع داده"}""", """{"en":"Boxes in labelled layers with arrows between them (a strategy map's cause and effect, a process map, a dependency view): the boxes and the arrows are the rows of two grid data sources (permission-checked); drawn on the server, right to left for a Persian reader, with a text list of the boxes and links.","fa":"جعبه‌ها در لایه‌های برچسب‌دار با پیکان میان آن‌ها (علت و معلول نقشه‌ی راهبرد، نقشه‌ی فرایند، نمای وابستگی): جعبه‌ها و پیکان‌ها ردیف‌های دو منبع داده‌ی جدول‌اند (با بررسی دسترسی)؛ روی سرور کشیده می‌شود، برای خواننده‌ی فارسی راست به چپ، با فهرست متنی جعبه‌ها و پیوندها."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true
                },
                "layers": {
                  "type": "array",
                  "required": true,
                  "description": "The layers in order: { key, title: { fa, en } }"
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The data source of the boxes: /d/{key}"
                },
                "idField": {
                  "type": "string",
                  "default": "id"
                },
                "layerField": {
                  "type": "string",
                  "required": true,
                  "description": "The field that holds the key of the box's layer"
                },
                "labelField": {
                  "type": "string",
                  "required": true
                },
                "toneField": {
                  "type": "string",
                  "description": "A field whose value picks the box's theme tone through tones"
                },
                "tones": {
                  "type": "object",
                  "description": "Value of toneField to a theme tone: success, info, warning, danger, primary, secondary"
                },
                "nodeUrl": {
                  "type": "string",
                  "description": "A link per box with {field} put in, for example /p/objective?id={id}"
                },
                "linksUrl": {
                  "type": "string",
                  "description": "The data source of the arrows: /d/{key}"
                },
                "fromField": {
                  "type": "string",
                  "default": "fromId"
                },
                "toField": {
                  "type": "string",
                  "default": "toId"
                },
                "linkLabelField": {
                  "type": "string"
                },
                "title": {
                  "type": "object",
                  "description": "The diagram's name for a screen reader: { fa, en }"
                }
              },
              "instances": [
                {
                  "id": "diagram",
                  "component": "layered-diagram",
                  "inputs": {
                    "id": "${id}",
                    "layers": "${layers}",
                    "title": "${title}"
                  },
                  "bindings": {
                    "diagram": {
                      "nodes": {
                        "source": "${url}",
                        "idField": "${idField}",
                        "layerField": "${layerField}",
                        "labelField": "${labelField}",
                        "toneField": "${toneField}",
                        "tones": "${tones}",
                        "url": "${nodeUrl}"
                      },
                      "links": {
                        "source": "${linksUrl}",
                        "fromField": "${fromField}",
                        "toField": "${toField}",
                        "labelField": "${linkLabelField}"
                      }
                    }
                  }
                }
              ]
            }
            """),
        new("component", "entity-list", """{"en":"List page of records","fa":"صفحه فهرست رکوردها"}""", """{"en":"A list page: the grid over a data source, with an optional new button. Used as the template of a page.","fa":"صفحه فهرست: جدول روی یک منبع داده، با دکمه جدید اختیاری. به‌عنوان قالب صفحه به کار می‌رود."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true,
                  "default": "${page}",
                  "description": "The id of the grid (also its saved views and column choices); the key of the page when not given"
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The url of the grid rows: /d/{key} of a grid data source"
                },
                "idField": {
                  "type": "string",
                  "required": true,
                  "default": "id",
                  "description": "The row property that holds the record id; id when not given"
                },
                "columns": {
                  "type": "array",
                  "required": true,
                  "description": "The grid columns (key, header, width, type, actions)"
                },
                "selectable": {
                  "type": "boolean",
                  "default": false
                },
                "newUrl": {
                  "type": "string",
                  "description": "Where the new button goes; no button without it"
                },
                "newLabel": {
                  "type": "text",
                  "description": "The label of the new button"
                },
                "newPermission": {
                  "type": "string",
                  "description": "SCRUM-1270: the permission the new button needs (the write permission of the save it leads to); shown to everyone who sees the page without it"
                },
                "texts": {
                  "type": "object",
                  "default": {
                    "search": {
                      "en": "Search",
                      "fa": "جستجو"
                    },
                    "columns": {
                      "en": "Columns",
                      "fa": "ستون‌ها"
                    },
                    "density": {
                      "en": "Density",
                      "fa": "تراکم"
                    },
                    "compact": {
                      "en": "Compact",
                      "fa": "فشرده"
                    },
                    "comfortable": {
                      "en": "Comfortable",
                      "fa": "راحت"
                    },
                    "export": {
                      "en": "Export",
                      "fa": "خروجی"
                    },
                    "views": {
                      "en": "Views",
                      "fa": "نماها"
                    },
                    "saveView": {
                      "en": "Save view",
                      "fa": "ذخیره نما"
                    },
                    "viewName": {
                      "en": "View name",
                      "fa": "نام نما"
                    },
                    "loading": {
                      "en": "Loading",
                      "fa": "در حال بارگذاری"
                    },
                    "empty": {
                      "en": "No rows",
                      "fa": "ردیفی نیست"
                    },
                    "error": {
                      "en": "Could not load",
                      "fa": "بارگذاری نشد"
                    },
                    "rows": {
                      "en": "{0} rows",
                      "fa": "{0} ردیف"
                    },
                    "selected": {
                      "en": "{0} selected",
                      "fa": "{0} انتخاب شد"
                    },
                    "selectAllMatching": {
                      "en": "Select all {0}",
                      "fa": "انتخاب همه {0}"
                    },
                    "clearSelection": {
                      "en": "Clear",
                      "fa": "پاک کردن"
                    },
                    "filter": {
                      "en": "Filter",
                      "fa": "فیلتر"
                    },
                    "delete": {
                      "en": "Delete",
                      "fa": "حذف"
                    }
                  },
                  "description": "The texts of the grid (search, columns, density, export, views, empty, error ...)"
                },
                "viewsKey": {
                  "type": "string",
                  "description": "Saved views of this grid are kept under this key; none without it"
                },
                "settings": {
                  "type": "object",
                  "description": "The personal settings of the grid (reading pane url, mark read and confirm actions, page sizes); none without it"
                },
                "exportUrl": {
                  "type": "string",
                  "description": "The export endpoint of the grid; no export without it"
                },
                "density": {
                  "type": "string",
                  "description": "compact or comfortable (the user can change it and the choice is remembered)"
                },
                "pageSize": {
                  "type": "number",
                  "description": "Rows per request (server paging); the grid shows only the rows in view"
                },
                "rowHeight": {
                  "type": "number",
                  "default": 36,
                  "description": "Fixed row height in pixels; keeps virtual scrolling aligned with the rendered rows"
                },
                "height": {
                  "type": "number",
                  "description": "Height of the scroll area in pixels"
                },
                "bulkActions": {
                  "type": "array",
                  "description": "Actions on the selected rows (key, label, url, confirm, tone); needs selectable"
                },
                "filters": {
                  "type": "array",
                  "description": "The filter bar above the grid (name, label, kind select, text or date, value {{params.name}}, options); the values come back as the query of the page and the url of the grid takes them (/d/key?f.name={{params.name|url}})"
                },
                "filtersResetUrl": {
                  "type": "string",
                  "description": "The page without a query, for the reset button of the filter bar"
                },
                "emphasisField": {
                  "type": "string",
                  "description": "A row property; rows where it is true are drawn with emphasis (bold), e.g. unread"
                },
                "rowToneField": {
                  "type": "string",
                  "description": "A row property naming a semantic row tone (danger, warning, muted, strikethrough)"
                },
                "bulkPosition": {
                  "type": "string",
                  "description": "Bulk bar placement: top (default) or bottom (persistent minimal bottom bar)"
                },
                "keys": {
                  "type": "array",
                  "description": "Keyboard shortcuts (key, label, and one of action: a row action key, href: a path, command: next, prev, select, open, search, density, clear, help)"
                },
                "variant": {
                  "type": "string",
                  "description": "Typed Baseline (SCRUM-1024: variant, default or none is the baseline): the general look of the grid (minimal: the SCRUM-846 look with an icon toolbar, the filter row behind a button and the page filters docked); none keeps the baseline grid"
                },
                "fit": {
                  "type": "string",
                  "description": "viewport fits the grid to the window (height and column widths); none keeps the declared height and widths"
                },
                "facets": {
                  "type": "object",
                  "description": "Clickable count pills in the footer: field (the column they filter) and source (a /d/ data source whose rows carry that field and a count)"
                },
                "dockLinks": {
                  "type": "object",
                  "description": "Links of a page region docked into the grid: from (the region id), to (toolbar or nav), nav (the nav strip id), icons (one icon per link: plus, excel, upload, link)"
                }
              },
              "regions": {
                "content": [
                  {
                    "id": "filters",
                    "if": "${filters}",
                    "component": "page-filters",
                    "inputs": {
                      "id": "${id}-filters",
                      "fields": "${filters}",
                      "resetUrl": "${filtersResetUrl}"
                    }
                  },
                  {
                    "id": "grid",
                    "component": "data-grid",
                    "settings": {
                      "selectable": "${selectable}",
                      "density": "${density}",
                      "pageSize": "${pageSize}",
                      "rowHeight": "${rowHeight}",
                      "height": "${height}",
                      "variant": "${variant}",
                      "fit": "${fit}"
                    },
                    "inputs": {
                      "id": "${id}",
                      "url": "${url}",
                      "idField": "${idField}",
                      "columns": "${columns}",
                      "texts": "${texts}",
                      "viewsKey": "${viewsKey}",
                      "settings": "${settings}",
                      "exportUrl": "${exportUrl}",
                      "bulkActions": "${bulkActions}",
                      "emphasisField": "${emphasisField}",
                      "rowToneField": "${rowToneField}",
                      "bulkPosition": "${bulkPosition}",
                      "keys": "${keys}",
                      "facets": "${facets}",
                      "dockLinks": "${dockLinks}"
                    }
                  }
                ],
                "toolbar": [
                  {
                    "id": "new",
                    "if": "${newUrl}",
                    "permission": "${newPermission}",
                    "component": "button",
                    "settings": {
                      "tone": "primary"
                    },
                    "inputs": {
                      "label": "${newLabel}",
                      "href": "${newUrl}"
                    }
                  }
                ]
              }
            }
            """),
        new("component", "entity-matrix", """{"en":"Editable matrix over a data source","fa":"ماتریس قابل ویرایش روی منبع داده"}""", """{"en":"Rows by columns of cells built from the rows of a grid data source (permission-checked); an edited cell posts { row, column, value, id } to a stored action. Used for FMEA / RCM grids, reliability tables and the extracted tables of the OCR review.","fa":"ماتریس سطر در ستون"}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The grid data source: /d/{key}"
                },
                "rowField": {
                  "type": "string",
                  "required": true
                },
                "columnField": {
                  "type": "string",
                  "required": true
                },
                "valueField": {
                  "type": "string",
                  "required": true
                },
                "rowLabelField": {
                  "type": "string"
                },
                "columnLabelField": {
                  "type": "string"
                },
                "idField": {
                  "type": "string",
                  "description": "The row property of the record id behind a cell"
                },
                "sort": {
                  "type": "string"
                },
                "cellType": {
                  "type": "string",
                  "default": "text",
                  "description": "text, number or select"
                },
                "choices": {
                  "type": "array",
                  "description": "Select choices { value, label }"
                },
                "actionUrl": {
                  "type": "string",
                  "description": "A stored action (/a/{key}) that saves an edited cell; read only without it"
                },
                "variant": {
                  "type": "string",
                  "description": "Typed Baseline (SCRUM-1024: variant, default or none is the baseline): none is the grid of values; heatmap reads only and tones each cell by its band (SCRUM-1008)"
                },
                "bands": {
                  "type": "array",
                  "description": "Heat-map bands { from, to, tone } (tone success, info, warning, danger, primary, secondary, light or dark); the first match wins"
                },
                "bandBy": {
                  "type": "string",
                  "default": "value",
                  "description": "value (the cell) or product (row key times column key, a likelihood by impact score)"
                },
                "cellUrl": {
                  "type": "string",
                  "description": "A link per heat-map cell with {row} and {column}, for example the list filtered by that cell"
                },
                "rows": {
                  "type": "array",
                  "description": "Fixed rows { key, label } (for example a 5 to 1 scale); without them the rows come from the data"
                },
                "columns": {
                  "type": "array",
                  "description": "Fixed columns { key, label }; without them the columns come from the data"
                }
              },
              "instances": [
                {
                  "id": "matrix",
                  "component": "matrix",
                  "settings": {
                    "cellType": "${cellType}",
                    "variant": "${variant}"
                  },
                  "inputs": {
                    "id": "${id}",
                    "choices": "${choices}",
                    "actionUrl": "${actionUrl}",
                    "bands": "${bands}",
                    "bandBy": "${bandBy}",
                    "cellUrl": "${cellUrl}",
                    "rows": "${rows}",
                    "columns": "${columns}"
                  },
                  "bindings": {
                    "matrix": {
                      "source": "${url}",
                      "rowField": "${rowField}",
                      "columnField": "${columnField}",
                      "valueField": "${valueField}",
                      "rowLabelField": "${rowLabelField}",
                      "columnLabelField": "${columnLabelField}",
                      "idField": "${idField}",
                      "sort": "${sort}"
                    }
                  }
                }
              ]
            }
            """),
        new("component", "entity-workflow", """{"en":"Workflow of a record","fa":"گردش‌کار یک رکورد"}""", """{"en":"The workflow of the record of a detail page: the stage stepper, the buttons of the actions the engine offers the signed-in user (with a comment box) and the history. Fed by a model-workflow data source (permission-checked); the buttons post to a workflow.transition action and come back to the page.","fa":"گردش‌کار رکورد یک صفحه‌ی جزئیات: مراحل، دکمه‌های اقدام‌هایی که موتور به کاربر واردشده پیشنهاد می‌دهد (با جعبه‌ی توضیح) و تاریخچه. از یک منبع داده‌ی model-workflow خوانده می‌شود (با بررسی دسترسی)؛ دکمه‌ها به یک کنش workflow.transition ارسال می‌شوند و به همین صفحه برمی‌گردند."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The model-workflow data source with the record id: /d/{key}?f.id={{params.id|url}}"
                },
                "action": {
                  "type": "string",
                  "description": "The workflow.transition action the buttons post to: /a/{key}. Without it the buttons are not shown."
                },
                "history": {
                  "type": "boolean",
                  "default": true,
                  "description": "Show the history"
                }
              },
              "instances": [
                {
                  "id": "stages",
                  "component": "stepper",
                  "inputs": {
                    "label": {
                      "en": "Stages",
                      "fa": "مراحل"
                    }
                  },
                  "bindings": {
                    "steps": {
                      "source": "${url}&f.part=stages",
                      "labelField": "label",
                      "stateField": "state"
                    }
                  }
                },
                {
                  "if": "${action}",
                  "id": "actions",
                  "component": "workflow-action-bar",
                  "inputs": {
                    "action": "${action}",
                    "commentLabel": {
                      "en": "Comment",
                      "fa": "توضیح"
                    },
                    "commentHint": {
                      "en": "Required to reject, return, hold or cancel",
                      "fa": "برای رد، برگشت، توقف یا لغو لازم است"
                    },
                    "none": {
                      "en": "No action is waiting for you on this record.",
                      "fa": "اقدامی در این رکورد منتظر شما نیست."
                    }
                  },
                  "bindings": {
                    "workflowActions": {
                      "source": "${url}&f.part=actions"
                    }
                  }
                },
                {
                  "if": "${history}",
                  "id": "history",
                  "component": "workflow-history",
                  "inputs": {
                    "id": "${id}-history",
                    "empty": {
                      "en": "No history yet",
                      "fa": "هنوز تاریخچه‌ای نیست"
                    }
                  },
                  "bindings": {
                    "workflowHistory": {
                      "source": "${url}&f.part=history"
                    }
                  }
                }
              ]
            }
            """),
        new("component", "related-table", """{"en":"Related records table","fa":"جدول رکوردهای وابسته"}""", """{"en":"A heading and a grid of the child records of the record shown on a details page (SCRUM-795). The url filters the child data source by the record id, for example /d/children?f.parentId={{params.id|url}}.","fa":"یک عنوان و جدول رکوردهای فرزند رکورد نمایش‌داده‌شده در صفحه جزئیات. نشانی منبع داده با شناسه رکورد فیلتر می‌شود."}""",
            """
            {
              "parameters": {
                "id": {
                  "type": "string",
                  "required": true,
                  "description": "The id of the table (unique on the page)"
                },
                "title": {
                  "type": "text",
                  "required": false,
                  "description": "The heading above the table (without it no heading is written)"
                },
                "url": {
                  "type": "string",
                  "required": true,
                  "description": "The url of the grid rows: /d/{key} of a grid data source, filtered by the record id (f.x={{params.id|url}})"
                },
                "idField": {
                  "type": "string",
                  "required": true,
                  "default": "id",
                  "description": "The row property that holds the id of a child record; id when not given"
                },
                "columns": {
                  "type": "array",
                  "required": true,
                  "description": "The grid columns (key, header, width, type, actions)"
                },
                "pageSize": {
                  "type": "number",
                  "default": 10,
                  "description": "Rows per request"
                },
                "height": {
                  "type": "number",
                  "default": 260,
                  "description": "Height of the scroll area in pixels"
                },
                "density": {
                  "type": "string",
                  "description": "compact or comfortable (the user can change it and the choice is remembered)"
                },
                "variant": {
                  "type": "string",
                  "default": "embedded",
                  "description": "Grid visual variant (default embedded for compact dashboard/child tables)"
                },
                "size": {
                  "type": "string",
                  "default": "sm",
                  "description": "Shared Typed Baseline size (sm, md, lg; default sm)"
                }
              },
              "instances": [
                {
                  "id": "title",
                  "component": "content-blocks",
                  "inputs": {
                    "id": "${id}-title",
                    "blocks": [
                      {
                        "type": "heading",
                        "level": 6,
                        "text": "${title}"
                      }
                    ]
                  },
                  "if": "${title}"
                },
                {
                  "id": "grid",
                  "component": "data-grid",
                  "settings": {
                    "pageSize": "${pageSize}",
                    "height": "${height}",
                    "density": "${density}",
                    "variant": "${variant}",
                    "size": "${size}"
                  },
                  "inputs": {
                    "id": "${id}",
                    "url": "${url}",
                    "idField": "${idField}",
                    "columns": "${columns}"
                  }
                }
              ]
            }
            """),
    ];

    /// <summary>The registered layouts (the frame of a page: containers and named regions).</summary>
    private static readonly Entry[] Layouts =
    [
        new("layout", "dashboard-page", """{"fa":"صفحه داشبورد","en":"Dashboard page"}""", """{"fa":"شاخص‌ها و نمودارها در یک شبکه","en":"Indicators and charts in a grid"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "vs-page",
                "children": [
                  {
                    "region": "header"
                  },
                  {
                    "region": "messages"
                  },
                  {
                    "tag": "section",
                    "css": "admin-kpi-grid",
                    "children": [
                      {
                        "region": "kpis"
                      }
                    ]
                  },
                  {
                    "tag": "div",
                    "css": "row g-3",
                    "children": [
                      {
                        "tag": "div",
                        "css": "col-lg-4",
                        "children": [
                          {
                            "region": "main"
                          }
                        ]
                      },
                      {
                        "tag": "div",
                        "css": "col-lg-4",
                        "children": [
                          {
                            "region": "middle"
                          }
                        ]
                      },
                      {
                        "tag": "div",
                        "css": "col-lg-4",
                        "children": [
                          {
                            "region": "side"
                          }
                        ]
                      }
                    ]
                  },
                  {
                    "region": "footer"
                  }
                ]
              }
            }
            """),
        new("layout", "detail-page", """{"fa":"صفحه جزئیات","en":"Detail page"}""", """{"fa":"نمایش یک رکورد با خلاصه، بخش‌ها و تاریخچه","en":"One record with summary, sections and history"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "vs-page",
                "children": [
                  {
                    "region": "header"
                  },
                  {
                    "region": "messages"
                  },
                  {
                    "region": "summary"
                  },
                  {
                    "tag": "div",
                    "css": "row g-3",
                    "children": [
                      {
                        "tag": "main",
                        "css": "col-lg-8",
                        "children": [
                          {
                            "region": "content",
                            "required": true
                          }
                        ]
                      },
                      {
                        "tag": "aside",
                        "css": "col-lg-4",
                        "children": [
                          {
                            "region": "side"
                          },
                          {
                            "region": "history"
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """),
        new("layout", "form-page", """{"fa":"صفحه فرم","en":"Form page"}""", """{"fa":"ورود یا ویرایش اطلاعات یک رکورد","en":"Entry or edit of one record"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "vs-page",
                "children": [
                  {
                    "region": "header"
                  },
                  {
                    "region": "messages"
                  },
                  {
                    "tag": "section",
                    "css": "content-card",
                    "children": [
                      {
                        "region": "content",
                        "required": true
                      },
                      {
                        "region": "actions"
                      }
                    ]
                  }
                ]
              }
            }
            """),
        new("layout", "list-page", """{"fa":"صفحه فهرست","en":"List page"}""", """{"fa":"فهرست رکوردها با نوار ابزار، فیلترها و جدول","en":"A record list with toolbar, filters and table"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "lp-page",
                "children": [
                  {
                    "region": "messages"
                  },
                  {
                    "region": "header"
                  },
                  {
                    "tag": "section",
                    "css": "lp-panel",
                    "children": [
                      {
                        "region": "toolbar"
                      },
                      {
                        "region": "kpis"
                      },
                      {
                        "region": "filters"
                      },
                      {
                        "region": "content",
                        "required": true
                      },
                      {
                        "region": "footer"
                      }
                    ]
                  }
                ]
              }
            }
            """),
        new("layout", "mailbox-page", """{"en":"Mailbox page","fa":"صفحه کارتابل"}""", """{"en":"A mailbox folder rail beside a record list","fa":"نوار پوشه‌های کارتابل در کنار فهرست رکوردها"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "lp-page",
                "children": [
                  {
                    "region": "messages"
                  },
                  {
                    "region": "header"
                  },
                  {
                    "tag": "div",
                    "css": "pems-mailbox",
                    "children": [
                      {
                        "tag": "aside",
                        "css": "pems-mailbox__rail",
                        "children": [
                          {
                            "tag": "div",
                            "css": "pems-mailbox__rail-body",
                            "children": [
                              {
                                "region": "side",
                                "required": true
                              }
                            ]
                          },
                          {
                            "tag": "div",
                            "css": "pems-mailbox__footer",
                            "children": [
                              {
                                "region": "side-footer"
                              }
                            ]
                          }
                        ]
                      },
                      {
                        "tag": "div",
                        "css": "pems-mailbox__main",
                        "children": [
                          {
                            "tag": "section",
                            "css": "lp-panel",
                            "children": [
                              {
                                "region": "toolbar"
                              },
                              {
                                "region": "kpis"
                              },
                              {
                                "region": "filters"
                              },
                              {
                                "region": "content",
                                "required": true
                              },
                              {
                                "region": "footer"
                              }
                            ]
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """),
        new("layout", "print-page", """{"en":"Printable page","fa":"صفحه قابل چاپ"}""", """{"en":"A narrow, chrome-free page for labels, forms and reports that are printed","fa":"صفحه باریک و بدون حاشیه برای چاپ"}""",
            """
            {
              "root": {
                "tag": "div",
                "css": "pems-print-page",
                "children": [
                  {
                    "region": "header"
                  },
                  {
                    "region": "content",
                    "required": true
                  },
                  {
                    "region": "footer"
                  }
                ]
              }
            }
            """),
    ];
}

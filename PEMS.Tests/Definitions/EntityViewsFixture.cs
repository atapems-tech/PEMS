namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1245: the entity-views template no page of the product used; it left the product and stays here so the view switcher (cards, kanban, calendar) keeps its test.</summary>
internal static class EntityViewsFixture
{
    public const string Payload =
        """
        {
          "parameters": {
            "id": {
              "type": "string",
              "required": true,
              "description": "The id of the views (prefix of each view)"
            },
            "url": {
              "type": "string",
              "required": true,
              "description": "The url of the rows: /d/{key} of a grid data source"
            },
            "fields": {
              "type": "object",
              "required": true,
              "description": "The row properties the views show: id, title, subtitle, badge, date, end, parent, group"
            },
            "groups": {
              "type": "array",
              "description": "Kanban columns: { value, label, tone }"
            },
            "moveUrl": {
              "type": "string",
              "description": "Kanban: a card move posts { id, to } here; calendar: { id, date }; gantt and timeline: { id, start, end } (an /a/{action} works)"
            },
            "itemUrl": {
              "type": "string",
              "description": "The link of a row; {id} is replaced"
            },
            "calendar": {
              "type": "string",
              "description": "gregorian or jalali"
            },
            "texts": {
              "type": "object",
              "default": {
                "loading": {
                  "en": "Loading",
                  "fa": "در حال بارگذاری"
                },
                "empty": {
                  "en": "Nothing here",
                  "fa": "موردی نیست"
                },
                "error": {
                  "en": "Could not load",
                  "fa": "بارگذاری نشد"
                },
                "more": {
                  "en": "More",
                  "fa": "بیشتر"
                },
                "today": {
                  "en": "Today",
                  "fa": "امروز"
                },
                "previous": {
                  "en": "Previous",
                  "fa": "قبلی"
                },
                "next": {
                  "en": "Next",
                  "fa": "بعدی"
                },
                "jalali": {
                  "en": "Jalali",
                  "fa": "شمسی"
                },
                "gregorian": {
                  "en": "Gregorian",
                  "fa": "میلادی"
                },
                "uncategorized": {
                  "en": "Other",
                  "fa": "سایر"
                },
                "moreItems": {
                  "en": "+{0} more",
                  "fa": "{0}+ مورد دیگر"
                }
              },
              "description": "The texts of the views"
            },
            "kanban": {
              "type": "boolean",
              "default": false
            },
            "calendarView": {
              "type": "boolean",
              "default": false
            },
            "timeline": {
              "type": "boolean",
              "default": false
            },
            "gantt": {
              "type": "boolean",
              "default": false
            },
            "tree": {
              "type": "boolean",
              "default": false
            }
          },
          "regions": {
            "header": [
              {
                "id": "switch-cards",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Cards",
                    "fa": "کارت‌ها"
                  },
                  "href": "?view=cards"
                }
              },
              {
                "id": "switch-kanban",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Board",
                    "fa": "تابلو"
                  },
                  "href": "?view=kanban"
                },
                "if": "${kanban}"
              },
              {
                "id": "switch-calendar",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Calendar",
                    "fa": "تقویم"
                  },
                  "href": "?view=calendar"
                },
                "if": "${calendarView}"
              },
              {
                "id": "switch-timeline",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Timeline",
                    "fa": "خط زمان"
                  },
                  "href": "?view=timeline"
                },
                "if": "${timeline}"
              },
              {
                "id": "switch-gantt",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Gantt",
                    "fa": "گانت"
                  },
                  "href": "?view=gantt"
                },
                "if": "${gantt}"
              },
              {
                "id": "switch-tree",
                "component": "button",
                "settings": {
                  "tone": "neutral"
                },
                "inputs": {
                  "label": {
                    "en": "Tree",
                    "fa": "درخت"
                  },
                  "href": "?view=tree"
                },
                "if": "${tree}"
              }
            ],
            "content": [
              {
                "id": "view-cards",
                "component": "data-view",
                "visible": "not (params.view in ['kanban', 'calendar', 'timeline', 'gantt', 'tree'])",
                "settings": {
                  "view": "cards",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-cards",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                }
              },
              {
                "id": "view-kanban",
                "component": "data-view",
                "visible": "params.view == 'kanban'",
                "settings": {
                  "view": "kanban",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-kanban",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                },
                "if": "${kanban}"
              },
              {
                "id": "view-calendar",
                "component": "data-view",
                "visible": "params.view == 'calendar'",
                "settings": {
                  "view": "calendar",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-calendar",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                },
                "if": "${calendarView}"
              },
              {
                "id": "view-timeline",
                "component": "data-view",
                "visible": "params.view == 'timeline'",
                "settings": {
                  "view": "timeline",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-timeline",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                },
                "if": "${timeline}"
              },
              {
                "id": "view-gantt",
                "component": "data-view",
                "visible": "params.view == 'gantt'",
                "settings": {
                  "view": "gantt",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-gantt",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                },
                "if": "${gantt}"
              },
              {
                "id": "view-tree",
                "component": "data-view",
                "visible": "params.view == 'tree'",
                "settings": {
                  "view": "tree",
                  "calendar": "${calendar}"
                },
                "inputs": {
                  "id": "${id}-tree",
                  "url": "${url}",
                  "fields": "${fields}",
                  "texts": "${texts}",
                  "groups": "${groups}",
                  "moveUrl": "${moveUrl}",
                  "itemUrl": "${itemUrl}"
                },
                "if": "${tree}"
              }
            ]
          }
        }
        """;
}

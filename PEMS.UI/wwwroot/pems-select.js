// PEMS.UI searchable select. Loaded once by the layout, after the vendored Tom Select (lib/tom-select, Apache-2.0).
//
// Every single <select class="form-select"> with MIN_OPTIONS or more options becomes a searchable dropdown; the markup stays a
// plain <select>, so the form posts and validates as before and the page's own "change" handlers keep working.
//   data-pems-select           enhance whatever the size (a form field with "searchable": true)
//   data-pems-select="off"     never enhance (a page that drives the select itself)
//   data-pems-select-source="Vendor"   large list: options come from the server search (/SearchApi?type=Vendor), with the
//                              same permission rules; the selected option of the markup stays as the initial value
//   data-pems-select-url="/X/Lookup"   large list from a page endpoint (?q= → { items: [{ value, text, sub?, ... }] })
//   data-pems-select-create    a typed value is allowed (data-create-text: localised "use {0}")
// Texts are inputs: the layout puts the localised texts on <body data-pems-select-*>.
// A multiple select with a remote source uses the same accessible, paged search and posts one value per selected item.
(function () {
    'use strict';

    var Dom = window.PemsDom;
    var MIN_OPTIONS = 2;   // every form/page dropdown is searchable by default (opt out via data-pems-select="off")
    var PAGE_SIZE = 20;
    var body = document.body;

    function selectText(name) { return (body && body.getAttribute('data-pems-select-' + name)) || ''; }

    function wanted(select) {
        if (select.tomselect || typeof window.TomSelect !== 'function') return false;
        if (select.classList.contains('pems-grid__pg-size')) return false;
        var flag = select.getAttribute('data-pems-select');
        if (flag === 'off') return false;
        if (flag !== null || isRemote(select)) return true;
        return (select.classList.contains('form-select') || select.classList.contains('pems-input')) && select.options.length >= MIN_OPTIONS;
    }

    // inside a modal or a dropdown panel the list opens in place: Bootstrap's focus trap would take the focus back from a list
    // attached to <body>, and a click in it would count as "outside" and close the panel
    function inlineHost(select) { return select.closest('.modal, .dropdown-menu, [data-pems-select-inline]'); }

    function messageDiv(kind, msg) {
        return Dom.tpl(kind === 'no-results' ? 'sel-no-results' : 'sel-loading', { text: msg });
    }

    function isRemote(select) {
        return select.hasAttribute('data-pems-select-source') || select.hasAttribute('data-pems-select-url');
    }

    /** The field whose value decides the choices of a searched select (data-pems-depends-on). */
    function parentOf(select) {
        var name = select.getAttribute('data-pems-depends-on');
        return name && isRemote(select) ? (select.form || document).querySelector('[name="' + name + '"]') : null;
    }

    /** The other field has a new value: what was chosen and found belongs to the old one. */
    function startAgain(select) {
        var ts = select.tomselect;
        ts.clear();
        ts.clearOptions();
        ts.clearPagination();
        ts.load('');
    }

    // data-pems-select-url: a page endpoint that answers ?q= with { items: [{ value, text, sub?, ...more }] }; the extra fields stay on
    // the option (tomselect.options[value]) for the page script, e.g. the description and unit of a part
    function urlOptions(select) {
        var url = select.getAttribute('data-pems-select-url'), parent = parentOf(select);
        function asked() {   // with the value of the field the choices depend on
            if (!parent) return url;
            var whole = new URL(url, location.href);
            whole.searchParams.set(select.getAttribute('data-pems-depends-arg'), parent.value);
            return whole.pathname + whole.search;
        }
        function pageUrl(q, page) { return Dom.withQuery(asked(), 'q=' + encodeURIComponent(q) + (page > 1 ? '&page=' + page : '')); }
        return pagedOptions(1, pageUrl, function (data) { return (data.items || []); }, function () { return true; }, 'focus');
    }

    // Results beyond the first page: Tom Select's virtual_scroll plugin asks for the next page when the list is scrolled to its end; the page
    // endpoint says hasMore (the SearchApi and a page endpoint that sends { items, hasMore } both do), so a list of 200,000 rows is read 20 at a time.
    // preload 'focus' shows the first page when the list opens, before a letter is typed.
    function pagedOptions(startPage, pageUrl, toItems, shouldLoad, preload) {
        return {
            plugins: ['virtual_scroll'],
            valueField: 'value',
            labelField: 'text',
            searchField: [],                 // the server ranks; Tom Select must not filter the page again
            preload: preload || false,
            loadThrottle: 300,
            shouldLoad: shouldLoad,
            firstUrl: function (q) { return pageUrl(q, startPage); },
            load: function (q, callback) {
                var self = this, current = self.getUrl(q), page = Number(new URL(current, location.href).searchParams.get('page') || startPage);
                self.pemsFailed = false;
                Dom.getJson(current)
                    .then(function (data) {
                        if (data.hasMore) self.setNextUrl(q, pageUrl(q, page + 1));
                        callback(toItems(data));
                    })
                    .catch(function () {
                        self.pemsFailed = true;
                        if (page > startPage) self.setNextUrl(q, current);   // scrolling on asks this page again
                        callback([]);
                    });
            }
        };
    }

    function remoteOptions(select) {
        if (select.hasAttribute('data-pems-select-url')) return urlOptions(select);
        var type = select.getAttribute('data-pems-select-source');
        var project = select.getAttribute('data-pems-select-project');
        function pageUrl(q, page) {
            var params = new URLSearchParams({ type: type, q: q, page: String(page), pageSize: String(PAGE_SIZE) });
            if (project) params.set('projectId', project);
            return '/SearchApi?' + params.toString();
        }
        return pagedOptions(1, pageUrl, function (data) {
            return (data.items || []).map(function (i) { return { value: String(i.id), text: i.label, sub: i.subLabel || '' }; });
        }, function (q) { return q.length >= 1; });
    }

    function hasBlank(select) { return Array.prototype.some.call(select.options, function (o) { return o.value === ''; }); }

    function baseSettings(select) {
        return {
            // "-- None --" / "All" stay real, selectable choices; a select without one never offers an empty choice
            // (Tom Select adds a blank <option> for its placeholder, which must not become selectable on a required field)
            allowEmptyOption: hasBlank(select),
            plugins: select.multiple ? ['remove_button'] : [],
            maxOptions: null,
            create: false,
            copyClassesToDropdown: false,
            dropdownParent: inlineHost(select) ? null : 'body',
            placeholder: select.getAttribute('data-placeholder') || selectText('placeholder'),
            searchField: ['text'],
            render: {
                no_results: function () { return messageDiv('no-results', selectText(this.pemsFailed ? 'error' : 'no-results')); },
                loading: function () { return messageDiv('spinner-text', selectText('loading')); }
            },
            onItemAdd: function () {   // the searched words go once a choice is taken, so that the next one can be looked for
                if (!select.multiple) return;
                this.setTextboxValue('');
                this.refreshOptions(this.isOpen);
            },
            onInitialize: function () {
                // keep the accessible name of the original control on the typing box
                var label = select.id && document.querySelector('label[for="' + select.id + '"]');
                var name = select.getAttribute('aria-label') || (label && label.textContent.trim());
                if (name && this.control_input) this.control_input.setAttribute('aria-label', name);
            }
        };
    }

    function settingsOf(select) {
        var settings = baseSettings(select);
        if (isRemote(select)) {
            var plugins = settings.plugins;
            Object.assign(settings, remoteOptions(select));
            settings.plugins = settings.plugins.concat(plugins);
            settings.render.loading_more = function () { return messageDiv('spinner-text', selectText(this.pemsFailed ? 'error' : 'loading')); };
            settings.render.no_more_results = function () { return ''; };
            settings.render.option = function (item, escape) {
                return '<div>' + escape(item.text) + (item.sub ? '<small class="d-block text-muted">' + escape(item.sub) + '</small>' : '') + '</div>';
            };
        }
        // data-pems-select-create: a typed value is allowed (e.g. a part that is not catalogued yet); data-create-text is the
        // localised "use …" line with {0} for the typed text
        if (select.hasAttribute('data-pems-select-create')) {
            var createText = select.getAttribute('data-create-text') || '{0}';
            Object.assign(settings, { create: true, createOnBlur: true, persist: false });
            settings.render.option_create = function (data, escape) {
                return '<div class="create">' + escape(createText).replace('{0}', '<strong>' + escape(data.input) + '</strong>') + '</div>';
            };
        }
        return settings;
    }

    // the values and texts of the options, whatever their order: Tom Select moves the selected <option> when a value is chosen
    function signature(select) {
        return Array.prototype.map.call(select.options, function (o) { return o.value + '\u0001' + o.text; }).sort().join('\u0002');
    }

    /** Reads the options of the page's <select> again and keeps what the page selected. */
    function reread(select) {
        var ts = select.tomselect, pageHasBlank = hasBlank(select), pageValue = select.value;
        ts.clear(true);        // clearOptions() keeps the selected item; drop it first (silently)
        ts.clearOptions();
        ts.sync();
        if (!pageHasBlank) ts.removeOption('');
        ts.setValue(pageValue, true);
        // clearOptions() makes Tom Select put a blank <option> into the select; keep a blank choice only if the page had one
        var blank = pageHasBlank ? null : select.querySelector('option[value=""]');
        if (blank) blank.remove();
    }

    function initSelect(select) {
        if (!wanted(select)) return;
        select.tomselect = new window.TomSelect(select, settingsOf(select));
        select.setAttribute('data-pems-select-ready', '');

        // a page that replaces the options (cascading dropdowns): only a real change of the option set is read again
        var known = signature(select);
        function refreshSelect() { reread(select); known = signature(select); }
        if (!isRemote(select)) {
            var observer = new MutationObserver(function () { if (signature(select) !== known) refreshSelect(); });
            observer.observe(select, { childList: true, subtree: true, characterData: true });
        }
        select.addEventListener('pems:select-refresh', refreshSelect);
        var parent = parentOf(select);
        if (parent) parent.addEventListener('change', function () { startAgain(select); });
    }

    // selects that arrive later too: a dialog, a part read again, rows added by a script; never the ones Tom Select makes itself
    Dom.mount('select', initSelect, '.ts-wrapper, .ts-dropdown');

    window.PemsSelect = { init: initSelect, refresh: function (select) { select.dispatchEvent(new Event('pems:select-refresh')); } };
})();

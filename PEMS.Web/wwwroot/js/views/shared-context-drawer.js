    (function () {
        var drawer = document.getElementById('pemsContextDrawer');
        if (!drawer) return;

        var loadedForKey = null, body = document.getElementById('pemsContextDrawerBody');
        var waiting = Array.prototype.slice.call(body.childNodes);   // the skeleton the server drew: shown again for every article that is read

        drawer.addEventListener('show.bs.offcanvas', function (evt) {
            var trigger = evt.relatedTarget;
            var contextKey = trigger ? trigger.getAttribute('data-context-key') : null;
            if (!contextKey || contextKey === loadedForKey) return;

            body.replaceChildren.apply(body, waiting);

            PemsFetch.answer(drawer.dataset.contextUrl + '?key=' + encodeURIComponent(contextKey))
                .then(function (r) { return r.json(); })
                .then(function (data) {
                    loadedForKey = contextKey;
                    if (!data.found) {
                        var empty = PemsTemplate.fragment('context-nocontent');
                        PemsTemplate.fill(empty.firstElementChild, { text: drawer.dataset.textNoContent });
                        PemsTemplate.fill(empty.lastElementChild, { link: { text: drawer.dataset.textBrowse, attrs: { href: drawer.dataset.indexUrl } } });
                        body.replaceChildren(empty);
                        return;
                    }
                    // the title and summary are plain text (the definition's fields): set as text, never parsed. Only the content is a finished,
                    // sanitized HTML fragment: parsed inertly, never concatenated
                    var article = PemsTemplate.fragment('context-article');
                    var root = article;
                    PemsTemplate.html(root.querySelector('[data-slot="content"]'), data.content);
                    PemsTemplate.fill(root, {
                        title: data.title,
                        summary: data.summary,
                        diagram: data.hasVisual ? { attrs: { href: data.articleUrl } } : null,
                        diagramText: drawer.dataset.textDiagram,
                        open: { attrs: { href: data.articleUrl } },
                        openText: drawer.dataset.textOpen,
                        relatedLabel: drawer.dataset.textRelated
                    });
                    var relatedBox = root.querySelector('[data-slot="relatedBox"]');
                    var relatedList = (data.relatedArticles || []);
                    if (relatedList.length === 0) {
                        if (relatedBox) relatedBox.remove();
                    } else {
                        var host = root.querySelector('[data-slot="related"]');
                        relatedList.forEach(function (r) {
                            var link = PemsTemplate.clone('context-related-link');
                            link.textContent = r.title;
                            link.setAttribute('href', drawer.dataset.articleUrl.replace('{code}', encodeURIComponent(r.code)));
                            host.appendChild(link);
                        });
                    }
                    body.replaceChildren.apply(body, Array.prototype.slice.call(root.childNodes));
                })
                .catch(function () {
                    body.replaceChildren(PemsTemplate.fill(PemsTemplate.clone('context-load-error'), { text: drawer.dataset.textError }));
                });
        });
    })();

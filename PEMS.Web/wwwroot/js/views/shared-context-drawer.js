    (function () {
        var drawer = document.getElementById('pemsContextDrawer');
        if (!drawer) return;

        var loadedForKey = null;

        drawer.addEventListener('show.bs.offcanvas', function (evt) {
            var trigger = evt.relatedTarget;
            var contextKey = trigger ? trigger.getAttribute('data-context-key') : null;
            if (!contextKey || contextKey === loadedForKey) return;

            var body = document.getElementById('pemsContextDrawerBody');
            PemsSkeleton.show(body, 'card');

            fetch(drawer.dataset.contextUrl + '?key=' + encodeURIComponent(contextKey))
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
                    // the title, summary and content come from the context endpoint as finished HTML: parsed inertly, never concatenated
                    var article = PemsTemplate.fragment('context-article');
                    var root = article;
                    PemsTemplate.html(root.querySelector('[data-slot="title"]'), data.title);
                    PemsTemplate.html(root.querySelector('[data-slot="summary"]'), data.summary);
                    PemsTemplate.html(root.querySelector('[data-slot="content"]'), data.content);
                    PemsTemplate.fill(root, {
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
                            PemsTemplate.html(link, r.title);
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

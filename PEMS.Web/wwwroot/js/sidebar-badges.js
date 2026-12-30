// The live counters of the sidebar: read at the start, every 60 seconds and at once after each notification of SignalR (notifications-hub.js).
// Only the keys drawn in this user's sidebar are asked for; the server checks the permission of each counter again.
(function () {
    var badges = document.querySelectorAll('.pems-sidebar [data-nav-badge]');
    if (!badges.length) return;

    var keys = Array.from(new Set(Array.from(badges).map(function (b) { return b.getAttribute('data-nav-badge'); })));
    var inFlight = false;

    function showCounts(counts) {
        badges.forEach(function (b) {
            var n = parseInt(counts[b.getAttribute('data-nav-badge')], 10) || 0;
            b.textContent = n > 99 ? '99+' : (n > 0 ? String(n) : '');
            b.classList.toggle('d-none', n <= 0);
            var link = b.closest('.nav-link');
            if (link) {
                var label = link.querySelector('.nav-label');
                // a screen reader hears "title: 5", so the colour is not needed
                b.setAttribute('aria-label', n > 0 ? (label ? label.textContent.trim() + ': ' : '') + n : '');
            }
        });
    }

    function refreshBadges() {
        if (inFlight || document.hidden) return;
        inFlight = true;
        var qs = keys.map(function (k) { return 'keys=' + encodeURIComponent(k); }).join('&');
        fetch('/NavigationBadge/Counts?' + qs, { cache: 'no-store', credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' } })
            .then(function (r) { return r.ok ? r.json() : null; })
            .then(function (d) { if (d) showCounts(d); })
            .catch(function () { /* a counter is optional: a network error must not disturb the page */ })
            .finally(function () { inFlight = false; });
    }

    refreshBadges();
    setInterval(refreshBadges, 60000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) refreshBadges(); });
    document.addEventListener('pems:notifications-changed', refreshBadges);
})();

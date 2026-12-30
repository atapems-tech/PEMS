// Live notifications (SignalR), a counter that follows the database, and the actions dismiss and mark all
(function () {
    var userId = document.body.getAttribute('data-user-id');
    if (!userId) return;

    function setBadge(count) {
        // the counters of the sidebar (sidebar-badges.js) are read again at every change of a notification
        document.dispatchEvent(new CustomEvent('pems:notifications-changed'));
        var badge = document.getElementById('notifBadge');
        if (!badge) return;
        count = parseInt(count, 10) || 0;
        badge.textContent = count > 0 ? String(count) : '';
        badge.classList.toggle('d-none', count <= 0);
    }

    // the number always comes from the server; counting here (+1) is not reliable
    function refreshCount() {
        return fetch('/x/notification-unread-count', { cache: 'no-store', credentials: 'same-origin' })
            .then(function (r) { return r.ok ? r.json() : null; })
            .then(function (d) { if (d) setBadge(d.unread); })
            .catch(function () { });
    }

    function hubToken() {
        var input = document.querySelector('#notifAf input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    function postNotification(url, id) {
        var body = new URLSearchParams();
        body.append('__RequestVerificationToken', hubToken());
        if (id) body.append('id', id);
        return fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: { 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json', 'Content-Type': 'application/x-www-form-urlencoded' },
            body: body.toString()
        }).then(function (r) { return r.ok ? r.json() : null; });
    }

    document.addEventListener('click', function (e) {
        var btn = e.target.closest('#notifDropdownBody [data-notif-action]');
        if (!btn) return;
        e.preventDefault();
        e.stopPropagation(); // the menu stays open

        var action = btn.getAttribute('data-notif-action');
        if (action === 'dismiss') {
            var id = btn.getAttribute('data-notif-id');
            postNotification('/a/notification-dismiss', id).then(function (d) {
                if (!d) return;
                var row = btn.closest('[data-notif-id]');
                if (row) row.remove();
                refreshCount();
            });
        } else if (action === 'markAll') {
            postNotification('/a/notification-mark-all-read').then(function (d) {
                if (!d) return;
                refreshCount();
                if (typeof loadNotifDropdown === 'function') loadNotifDropdown();
            });
        }
    });

    if (typeof signalR === 'undefined') { refreshCount(); return; }

    // the server takes the user from the sign-in cookie; no user id is sent from here
    var connection = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/notifications')
        .withAutomaticReconnect()
        .build();

    connection.on('ReceiveNotification', function (n, unread) {
        if (typeof showLiveToast === 'function') showLiveToast(n.title, false);
        setBadge(unread);
    });

    connection.on('UnreadCountChanged', setBadge);

    // for notifications that came while the connection was lost
    connection.onreconnected(refreshCount);

    connection.start()
        .then(refreshCount)
        .catch(function () { /* the live connection is optional: the page works without it */ });
})();

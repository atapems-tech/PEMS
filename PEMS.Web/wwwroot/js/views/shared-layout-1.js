        async function loadNotifDropdown() {
            if (window.PemsNotificationList) await window.PemsNotificationList.load();
        }

        function showLiveToast(message, isError) {
            const area = document.getElementById('liveToastArea');
            const el = PemsTemplate.fill(PemsTemplate.clone(isError ? 'toast-notif-error' : 'toast-notif'), { message: message });
            area.appendChild(el);
            new bootstrap.Toast(el, { delay: 6000 }).show();
        }

        document.addEventListener('DOMContentLoaded', function () {
            document.querySelectorAll('.toast').forEach(function (el) {
                new bootstrap.Toast(el).show();
            });

            const toggleBtn = document.getElementById('sidebarToggleBtn');
            const sidebar = document.querySelector('.pems-sidebar');
            if (toggleBtn && sidebar) {
                toggleBtn.addEventListener('click', function () {
                    if (window.innerWidth >= 992) {
                        sidebar.classList.toggle('pems-collapsed');
                        // a side bar that is fully hidden (not only a rail of icons) needs no room: the styles read this class of the body
                        document.body.classList.toggle('pems-sidebar-fully-hidden', sidebar.classList.contains('pems-collapsed'));
                    } else {
                        sidebar.classList.toggle('pems-opened');
                    }
                });
            }

            window.addEventListener('pageshow', function (event) {
                if (event.persisted) window.location.reload();
            });

            document.querySelectorAll('.culture-switch, .theme-switch').forEach(function (link) {
                link.addEventListener('click', function () {
                    document.documentElement.setAttribute('data-culture-switching', 'true');
                    document.body.style.visibility = 'hidden';
                });
            });
        });

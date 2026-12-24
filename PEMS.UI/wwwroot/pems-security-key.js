// SCRUM-1370: a form that registers a security key of the device (pems-security-key-form). The ceremony is pemsRegisterPasskey of webauthn.js; this only gives it the name and
// the antiforgery token of the form, opens the page again when it worked and shows why when it did not.
(function () {
    'use strict';

    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (!form.hasAttribute('data-pems-security-key')) return;
        e.preventDefault();
        var error = form.querySelector('[data-pems-security-key-error]');
        function refuse(text) {
            error.textContent = text || error.getAttribute('data-pems-security-key-error');
            error.hidden = false;
        }
        error.hidden = true;
        window.pemsRegisterPasskey(form.querySelector('input[type="text"]').value, form.getAttribute('data-pems-security-key'))
            .then(function (result) { if (result.success) location.reload(); else refuse(result.error); }, function () { refuse(); });
    });
})();

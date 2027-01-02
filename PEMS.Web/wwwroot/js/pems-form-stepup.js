// SCRUM-817: a form whose action needs a security-key confirmation (stepUp): the host answered the first post with the form again and this marker.
// The ceremony runs once here (pemsPerformStepUp of webauthn.js), the answer goes into the form as a hidden field and the same form is posted again.
// A form with a password asks before its first post ("data-first"): the host never writes a password back into a page, so a second post would lack it.
(function () {
    "use strict";
    var marker = document.getElementById("pems-stepup-marker");
    if (!marker || typeof window.pemsPerformStepUp !== "function") return;
    var form = document.querySelector('form[action^="/f/"]');
    if (!form) return;

    function put(name, value) {
        var field = form.querySelector('input[name="' + name + '"]');
        if (!field) { field = document.createElement("input"); field.type = "hidden"; field.name = name; form.appendChild(field); }
        field.value = value;
    }

    function askKey(post) {
        return window.pemsPerformStepUp().then(function (result) {
            if (!result || !result.success) {
                marker.removeAttribute("hidden");
                marker.className = "alert alert-danger";
                marker.textContent = (result && result.error) || window.passkeyText("confirmStopped");
                return;
            }
            put("webAuthnAssertionJson", result.assertionResponseJson);
            post();
        });
    }

    if (!marker.hasAttribute("data-first")) { askKey(function () { form.submit(); }); return; }
    var asks = false, confirmed = false;
    form.addEventListener("submit", function (e) {
        if (confirmed || e.defaultPrevented) return;
        e.preventDefault();
        if (asks) return;
        asks = true;
        askKey(function () { confirmed = true; form.requestSubmit(e.submitter); }).finally(function () { asks = false; });
    });
})();

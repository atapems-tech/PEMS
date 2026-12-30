// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// ==============================================================================
// The one place that starts the tooltips of Bootstrap. An element that has one is left alone, so a page that adds content later (such as in a modal) may call
// window.PemsTooltips.init() again.
// ==============================================================================
window.PemsTooltips = {
    init: function (root) {
        var scope = root || document;
        var elements = scope.querySelectorAll('[data-bs-toggle="tooltip"]');
        elements.forEach(function (el) {
            if (!bootstrap.Tooltip.getInstance(el)) {
                new bootstrap.Tooltip(el);
            }
        });
    }
};

document.addEventListener('DOMContentLoaded', function () {
    window.PemsTooltips.init();
});

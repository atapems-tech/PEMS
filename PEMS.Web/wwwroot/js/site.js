// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// ==============================================================================
// طبق «PEMS — Engineering Documents Density/Search Consolidation» بند ۵۸: قبلاً هیچ
// نقطه‌ی مرکزی برای فعال‌سازی Tooltip های Bootstrap وجود نداشت - هر صفحه‌ای که لازم داشت
// باید خودش یک بلوک <script> جدا می‌نوشت. این‌جا فقط یک نقطه‌ی مشترک و Idempotent است
// (بررسی می‌کند که یک المان قبلاً Instance نگرفته باشد، قبل از دوباره init کردنش) - هر
// صفحه‌ای که بعداً محتوای پویا اضافه می‌کند (مثلاً بعد از باز شدن یک Modal) می‌تواند
// window.PemsTooltips.init() را دوباره صدا بزند، بدون خطر Double-Init.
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

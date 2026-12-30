// The service worker lets a phone install the site.
if ('serviceWorker' in navigator) {
    window.addEventListener('load', function () {
        navigator.serviceWorker.register('/service-worker.js').catch(function () { /* not essential */ });
    });
}

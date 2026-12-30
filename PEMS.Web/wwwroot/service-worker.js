// The least a phone needs to install the site. Nothing is kept for offline use on purpose: PEMS is about safety and must not show old data for the decision on
// a permit.
self.addEventListener("install", () => {
    self.skipWaiting();
});

self.addEventListener("activate", (event) => {
    event.waitUntil(self.clients.claim());
});

self.addEventListener("fetch", () => {
    // nothing is intercepted: every request goes to the network
});

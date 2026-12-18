// MasterPOS service worker — app-shell cache for static assets, network-only
// for API calls. Build hashed filenames (index-*.js / index-*.css / asset-*)
// mean cache-first is safe: a changed file gets a new name and is fetched
// fresh; a hit is guaranteed immutable. v5 (12/16/2026): the rebrand —
// stale-while-revalidate kept serving the PREVIOUS logo/banner after the
// swap, so the version bump wipes every cached asset on the next load and
// the new brand appears immediately.
const STATIC_CACHE = 'masterpos-static-v5';

self.addEventListener('install', () => {
  self.skipWaiting();
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) =>
        Promise.all(keys.filter((k) => k !== STATIC_CACHE).map((k) => caches.delete(k))),
      )
      .then(() => self.clients.claim()),
  );
});

self.addEventListener('fetch', (event) => {
  const { request } = event;
  if (request.method !== 'GET') return;

  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;

  // API traffic and streaming/SSE stays on the network, never cached.
  if (url.pathname.startsWith('/api/')) return;

  // The Aqsa Kitchen site (/site/) is a separate, UNSHED site whose files
  // change with every deploy — serving it from this app-shell cache would
  // hand visitors the previous js/order.js after each release (seen on
  // 12/10/2026: the menu rendered with no pictures while the API already
  // returned imagePath). Let the browser's own cache handle it; the server
  // sends no-cache for /site/, so it always revalidates.
  if (url.pathname.startsWith('/site/')) return;

  const isAsset =
    /\.(js|css|png|svg|ico|webmanifest|woff2?|ttf)$/.test(url.pathname) ||
    /\/(assets|fonts)\//.test(url.pathname);

  if (isAsset) {
    // Build hashes (under /assets/) are immutable filenames: cache-first.
    // Everything else (logo.png, favicon.png, pwa-*.png, manifest) is served
    // stale-while-revalidated so a changed logo is picked up on the next load.
    if (url.pathname.startsWith('/assets/')) {
      event.respondWith(
        caches.match(request).then((cached) => cached || fetch(request).then((res) => {
          const copy = res.clone();
          caches.open(STATIC_CACHE).then((cache) => cache.put(request, copy));
          return res;
        })),
      );
    } else {
      event.respondWith(
        caches.match(request).then((cached) => {
          if (cached) {
            fetch(request)
              .then((res) => {
                const copy = res.clone();
                caches.open(STATIC_CACHE).then((cache) => cache.put(request, copy));
              })
              .catch(() => {});
            return cached;
          }
          return fetch(request).then((res) => {
            const copy = res.clone();
            caches.open(STATIC_CACHE).then((cache) => cache.put(request, copy));
            return res;
          }).catch(() => Response.error());
        }),
      );
    }
  } else if (request.mode === 'navigate') {
    // HTML navigations: network first so the app never serves a stale shell,
    // falling back to the last cached index.html only when offline. A 5xx
    // from the origin (an API restart, a tunnel blip — QA BUG-001 saw a raw
    // Cloudflare 502 replace the whole SPA) is treated like being offline:
    // the operator gets the last known app instead of an error page; API
    // calls inside it will retry and report on their own.
    event.respondWith(
      fetch(request)
        .then((res) => {
          if (res.ok) {
            const copy = res.clone();
            caches.open(STATIC_CACHE).then((cache) => cache.put(request, copy));
            return res;
          }
          return caches.match(request).then((cached) => cached || caches.match('/'));
        })
        .catch(() => caches.match(request).then((cached) => cached || caches.match('/'))),
    );
  }
});
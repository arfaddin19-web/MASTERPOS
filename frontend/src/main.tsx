import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import App from './App.tsx';
import { AuthProvider } from './auth/AuthContext.tsx';
import { PRODUCT_NAME, EDITION } from './lib/edition.ts';
import './styles/global.css';
import './styles/hms.css';

// Brand the document before paint so the browser tab and iOS home-screen name
// match the edition (MasterPOS vs MPOS Hotel). index.html carries the POS name
// as the static default; the hotel build overrides it here.
document.title = PRODUCT_NAME;
document.querySelector('meta[name="apple-mobile-web-app-title"]')?.setAttribute('content', PRODUCT_NAME);
// Edition hook for CSS: edition-only overrides (the canteen build's compact
// product cards) are scoped to `html.edition-<slug>` so they can never leak
// into the POS or Hotel builds, which share this stylesheet.
document.documentElement.classList.add(`edition-${EDITION}`);

const queryClient = new QueryClient({
  defaultOptions: { queries: { retry: 1, staleTime: 15_000 } },
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AuthProvider>
          <App />
        </AuthProvider>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);

// PWA service worker: service workers only work in secure contexts (https or
// localhost), and the live LAN app is served over plain http, so skip
// registration there rather than log a failed-registration error. It activates
// automatically for any future https deployment.
if (import.meta.env.PROD && 'serviceWorker' in navigator && window.isSecureContext) {
  navigator.serviceWorker.register('/sw.js').catch(() => {});
}

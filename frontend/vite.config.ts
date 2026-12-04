import react from '@vitejs/plugin-react';
import { defineConfig, type Plugin } from 'vite';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

// PWA manifest + static <title> branding per edition. public/ can hold only
// one manifest, and index.html is shared, so a build rewrites the copied
// dist/ files to match: a plain POS build keeps the MasterPOS identity,
// `--mode hotel` swaps in MPOS Hotel, `--mode canteen` in MPOS CMS. (The app's
// own runtime branding — tab title, topbar — is handled in src/lib/edition.ts,
// which reads the same VITE_EDITION this map is keyed on.)
interface Brand {
  name: string;
  short_name: string;
  description: string;
}

const BRANDS: Record<string, Brand> = {
  pos: {
    name: 'MasterPOS - Point of Sale & ERP',
    short_name: 'MasterPOS',
    description:
      'MasterPOS: point of sale, inventory, purchasing and accounts, from any device on the local network.',
  },
  hotel: {
    name: 'MPOS Hotel - Hotel Management System',
    short_name: 'MPOS Hotel',
    description:
      'MPOS Hotel: manage rooms, rates and front desk, with a built-in restaurant point of sale for guests and walk-in diners, from any device on the local network.',
  },
  canteen: {
    name: 'MPOS CMS - Canteen Management Software',
    short_name: 'MPOS CMS',
    description:
      'MPOS CMS: canteen ordering, counter billing, stock and accounts, from any device on the local network.',
  },
};

function editionBranding(mode: string): Plugin {
  // Unknown/absent mode (a plain `vite build` runs as "production") → POS.
  const brand = BRANDS[mode] ?? BRANDS.pos;
  return {
    name: 'masterpos-edition-branding',
    closeBundle() {
      const manifestFile = resolve(process.cwd(), 'dist/manifest.webmanifest');
      if (existsSync(manifestFile)) {
        const manifest = {
          ...(JSON.parse(readFileSync(manifestFile, 'utf8')) as Record<string, unknown>),
          ...brand,
        };
        writeFileSync(manifestFile, `${JSON.stringify(manifest, null, 2)}\n`);
      }
      // main.tsx rewrites these at runtime from PRODUCT_NAME, but the pre-JS
      // paint and the PWA install prompt read the markup — without this the
      // canteen build would flash "MasterPOS" before React mounts.
      const htmlFile = resolve(process.cwd(), 'dist/index.html');
      if (existsSync(htmlFile)) {
        const html = readFileSync(htmlFile, 'utf8')
          .replace(/<title>[^<]*<\/title>/, `<title>${brand.short_name}</title>`)
          .replace(/(<meta name="apple-mobile-web-app-title" content=")[^"]*(")/, `$1${brand.short_name}$2`);
        writeFileSync(htmlFile, html);
      }
    },
  };
}

// Dev-time proxy to the local backend — avoids needing CORS middleware in
// the API at all, since the browser sees every request as same-origin.
// A production build is meant to be served from the same origin as the API
// (or behind the same reverse proxy) per the backend's local-install
// deployment model, so this proxy is dev-only; VITE_API_BASE_URL overrides
// api/client.ts's baseURL if a different setup is ever needed.
export default defineConfig(({ mode }) => ({
  plugins: [react(), editionBranding(mode)],
  server: {
    host: true,
    proxy: {
      '/api': {
        target: process.env.VITE_BACKEND_URL ?? 'http://localhost:5285',
        changeOrigin: true,
      },
    },
  },
  build: {
    // Don't let the CSS minifier rewrite `@media (max-width: 760px)` into the
    // newer range syntax `@media (width<=760px)`. Range queries only work in
    // Chrome 104+/Safari 16.4+, and the POS terminals/phones on restaurant
    // LANs can be older Android WebViews — where the range form is silently
    // dropped and the whole mobile layout (hamburger, stacked POS panes,
    // cards) never applies. Keeping classic max-width keeps the responsive
    // rules working everywhere the <meta viewport> tag is respected.
    cssMinify: false,
  },
}));

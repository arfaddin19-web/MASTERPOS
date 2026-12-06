import type { CapacitorConfig } from '@capacitor/cli';

// Step 2 of docs/PARITY-PLAN.md — the staff app (D6: wrap the React build,
// never reimplement it).
//
// The decision that shaped this file (D8, recorded there): CAPACITOR WITH
// BUNDLED ASSETS, not a TWA and not a remote-URL shell.
//
//   * Bundled assets => one origin for the whole UI, so the server picker,
//     sessionStorage token and masterpos.server all live somewhere stable
//     and "change server" is just a route, never a WebView navigation.
//   * CapacitorHttp enabled => every axios call leaves through the NATIVE
//     HTTP stack instead of the WebView's, so the WebView's CORS rules do
//     not apply. That is what lets ONE build talk to the cloud VPS over
//     public HTTPS *and* to a local install over plain http://<lan>:5285 or
//     a self-signed https://<lan> -- the exact cases D6 said a plain TWA
//     could not reach.
//   * androidScheme https => the bundled origin is https://localhost, which
//     is what network_security_config.xml (see android/) is written against.
//
// The UI therefore ships inside the APK while the API is whatever server the
// operator picks. api/client.ts resolves that at runtime from
// masterpos.server -- there is NO server URL baked in here on purpose: a
// build must never be tied to one deployment.
const config: CapacitorConfig = {
  appId: 'com.masterpos.app',
  appName: 'MasterPOS',
  webDir: 'dist',
  server: {
    // Bundled assets served over https://localhost (Capacitor 9 default is
    // 'https'; stated explicitly because the network-security config and the
    // X-Device-Id/origin assumptions below both depend on it).
    androidScheme: 'https',
    // No server.url: the app must not silently load a remote site. The
    // operator chooses the server on first run (see the launcher flow).
    // Never set catchAllNavigation / allowNavigation to '*' -- that would
    // hand the Capacitor bridge to whatever host a user types.
  },
  android: {
    // Mixed content stays blocked: an https://localhost page must not be
    // able to pull http:// resources. API calls do not go through the
    // WebView at all (CapacitorHttp), so nothing here needs to be relaxed.
    allowMixedContent: false,
    captureInput: true,
    webContentsDebuggingEnabled: false,
  },
  plugins: {
    // The whole point of choosing Capacitor over a TWA: native HTTP for the
    // app's API traffic, so LAN IPs, plain HTTP and self-signed certificates
    // all work without the origin needing to be CORS- or trust-whitelisted.
    CapacitorHttp: {
      enabled: true,
    },
  },
};

export default config;

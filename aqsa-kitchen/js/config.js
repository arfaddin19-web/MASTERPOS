/* ==========================================================================
   Aqsa Kitchen -- ordering configuration
   --------------------------------------------------------------------------
   apiBase   '' = SAME ORIGIN. This is the supported setup: the site is served
             BY the API at /site/ (deploy scripts copy aqsa-kitchen into
             wwwroot/site), so ordering calls need no CORS and no absolute
             URL. Set an absolute origin only if the site is hosted somewhere
             else -- then add that origin to the API's Cors:AllowedOrigins.
   siteKey   Must match WebOrders:SiteKey in the API's appsettings.json.
             It appears in the page source BY DESIGN (a static site cannot
             keep a secret): it stops stray bots and cross-site posts, while
             the server's per-IP rate limit is the real defence. Compared in
             constant time server-side.
   orderEnabled  false hides the ordering UI entirely (the site stays a
             brochure) -- useful before the server side is switched on.
   ========================================================================== */
window.AQSA_CONFIG = {
  apiBase: "",
  siteKey: "0fa2203208e358f4849653189eb200e48295f03f5c58fb85",
  currency: "Rs",
  orderEnabled: true
};

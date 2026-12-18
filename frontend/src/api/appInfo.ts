import { apiClient } from './client';

/** Build/version of the running API, shown in the app footer — plus the two
 *  signals the login screen uses to say WHO this is (PARITY D4,
 *  docs/PARITY-PLAN.md: Username + Password on both hosts, NO org field):
 *
 *  - `org`/`orgName`: the tenant this HOST names. Set only when the caller
 *    opened a client subdomain (`kathmanducafe.mpossoftware.com`) — there the
 *    URL IS the org code, so this becomes the "Signing in to …" line and the
 *    slug is re-sent on login to survive a proxy that rewrites Host.
 *    Branded hosts are a Cloud concept.
 *  - `localOrg`/`localOrgName`: this install's own company, returned only
 *    when the database holds exactly one (never guessed). Feeds the same
 *    "Signing in to …" line so a local login reads like a branded cloud one.
 *    `localOrg` (the code) is unused by the form since the field was
 *    deleted; `localOrgName` still arrives where the slug is NULL — installs
 *    set up before 11/21/2026 predate slug derivation.
 *
 *  Defaults to OnPrem/no-org so an older API that doesn't send the fields
 *  still renders. */
export async function getAppInfo(): Promise<{
  version: string;
  mode: 'OnPrem' | 'Cloud';
  org?: string;
  orgName?: string;
  localOrg?: string;
  localOrgName?: string;
  /** Public booking engine on? Absent on older APIs → true keeps the old
   *  behaviour (ask the server and let its answer drive the page). */
  bookingEnabled?: boolean;
}> {
  const { data } = await apiClient.get<{
    version: string;
    mode?: string;
    org?: string;
    orgName?: string;
    localOrg?: string;
    localOrgName?: string;
    bookingEnabled?: boolean;
  }>('/app-info/version');
  return {
    version: data.version,
    mode: data.mode === 'Cloud' ? 'Cloud' : 'OnPrem',
    org: data.org || undefined,
    orgName: data.orgName || undefined,
    localOrg: data.localOrg || undefined,
    localOrgName: data.localOrgName || undefined,
    bookingEnabled: data.bookingEnabled ?? true,
  };
}

/** Build/version of the running API, shown in the app footer. */
export async function getAppVersion() {
  return (await getAppInfo()).version;
}

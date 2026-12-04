import { apiClient } from './client';

/** Build/version of the running API, shown in the app footer — plus the
 *  deployment mode, which drives the login form (Cloud shows the
 *  organisation-code field; OnPrem never does), and — since branded-host
 *  resolution — the tenant this HOST names: when the caller opened a client
 *  subdomain (`kathmanducafe.mpossoftware.com`) the server returns
 *  `org`/`orgName` and the form skips the org field entirely (the client
 *  just types username+password). Defaults to OnPrem/no-org so an older API
 *  that doesn't send the fields renders the classic form. */
export async function getAppInfo(): Promise<{
  version: string;
  mode: 'OnPrem' | 'Cloud';
  org?: string;
  orgName?: string;
}> {
  const { data } = await apiClient.get<{
    version: string;
    mode?: string;
    org?: string;
    orgName?: string;
  }>('/app-info/version');
  return {
    version: data.version,
    mode: data.mode === 'Cloud' ? 'Cloud' : 'OnPrem',
    org: data.org || undefined,
    orgName: data.orgName || undefined,
  };
}

/** Build/version of the running API, shown in the app footer. */
export async function getAppVersion() {
  return (await getAppInfo()).version;
}

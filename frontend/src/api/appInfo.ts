import { apiClient } from './client';

/** Build/version of the running API, shown in the app footer — plus the
 *  deployment mode and the two things that decide the org field on the
 *  login screen (PARITY D4, docs/PARITY-PLAN.md: the SAME three-field form
 *  on both hosts):
 *
 *  - `org`/`orgName`: the tenant this HOST names. Set only when the caller
 *    opened a client subdomain (`kathmanducafe.mpossoftware.com`) — then the
 *    form hides the org field entirely, because the URL already says which
 *    business this is. Branded hosts are a Cloud concept.
 *  - `localOrg`/`localOrgName`: the single organisation on a LOCAL install.
 *    Returned whenever the database holds exactly one company (never
 *    guessed otherwise), so a local install pre-fills the org field with its
 *    own code instead of showing a form that differs from Cloud's. OnPrem
 *    login ignores the field server-side — this is what the operator SEES.
 *
 *  Defaults to OnPrem/no-org so an older API that doesn't send the fields
 *  renders the classic form. */
export async function getAppInfo(): Promise<{
  version: string;
  mode: 'OnPrem' | 'Cloud';
  org?: string;
  orgName?: string;
  localOrg?: string;
  localOrgName?: string;
}> {
  const { data } = await apiClient.get<{
    version: string;
    mode?: string;
    org?: string;
    orgName?: string;
    localOrg?: string;
    localOrgName?: string;
  }>('/app-info/version');
  return {
    version: data.version,
    mode: data.mode === 'Cloud' ? 'Cloud' : 'OnPrem',
    org: data.org || undefined,
    orgName: data.orgName || undefined,
    localOrg: data.localOrg || undefined,
    localOrgName: data.localOrgName || undefined,
  };
}

/** Build/version of the running API, shown in the app footer. */
export async function getAppVersion() {
  return (await getAppInfo()).version;
}

import { useQuery } from '@tanstack/react-query';
import { useAuth } from '../auth/AuthContext';
import { getCompanyProfile } from '../api/settings';
import { getAppVersion } from '../api/appInfo';
import { IS_CANTEEN } from '../lib/edition';

/** Fixed strip along the bottom of every non-bare page: who this install
 *  belongs to (company / address / branch) and the running software version.
 *
 *  The branch is only meaningful when the company actually runs more than one
 *  ("Branch available" on in Settings > Company). With a single setup the
 *  primary branch is just the company itself, so printing it is noise. */
export function AppFooter() {
  const { session } = useAuth();
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const versionQuery = useQuery({ queryKey: ['app-version'], queryFn: getAppVersion, staleTime: Infinity });

  const profile = profileQuery.data;
  const company = profile?.companyName ?? session?.companyName ?? '';
  const place = [profile?.address, profile?.city].filter(Boolean).join(', ');
  const branch = profile?.hasBranches ? profile.branchName ?? '' : '';
  const version = versionQuery.data;

  return (
    <footer className="app-footer">
      {company && <span className="af-item af-strong">{company}</span>}
      {place && <span className="af-item">{place}</span>}
      {branch && <span className="af-item">Branch: {branch}</span>}
      <span className="af-item af-version">{IS_CANTEEN ? 'MPOS CMS' : 'MPOS'}{version ? ` v${version}` : ''}</span>
    </footer>
  );
}

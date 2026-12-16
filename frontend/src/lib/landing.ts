import { NAV_SECTIONS } from '../nav';
import { IS_HOTEL } from './edition';

/** The page a signed-in user should land on: the Dashboard when their role can
 *  view it, otherwise the first nav destination they're allowed to open (a
 *  waiter lands on POS), and finally /login if they can see nothing at all.
 *  Used after login and whenever a route guard has to bounce a denied user —
 *  never bounce to /dashboard unconditionally, since a waiter can't open it.
 *  Hotel edition: the Dashboard heading is out of the nav, so landing on it
 *  would strand the user on an orphan page — fall through to the first
 *  allowed hotel destination (Room Board for a full admin). */
export function landingPath(hasFeatureView: (feature: string) => boolean): string {
  if (!IS_HOTEL && hasFeatureView('Dashboard')) return '/dashboard';
  for (const section of NAV_SECTIONS) {
    for (const item of section.items) {
      if (item.to && item.feature && hasFeatureView(item.feature)) return item.to;
      for (const child of item.children ?? []) {
        if (child.to && child.feature && hasFeatureView(child.feature)) return child.to;
      }
    }
  }
  return '/login';
}

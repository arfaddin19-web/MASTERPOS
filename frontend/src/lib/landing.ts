import { NAV_SECTIONS } from '../nav';

/** The page a signed-in user should land on: the Dashboard when their role can
 *  view it, otherwise the first nav destination they're allowed to open (a
 *  waiter lands on POS), and finally /login if they can see nothing at all.
 *  Used after login and whenever a route guard has to bounce a denied user —
 *  never bounce to /dashboard unconditionally, since a waiter can't open it. */
export function landingPath(hasFeatureView: (feature: string) => boolean): string {
  if (hasFeatureView('Dashboard')) return '/dashboard';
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

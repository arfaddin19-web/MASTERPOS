import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { NavLink, useLocation } from 'react-router-dom';
import { sessionCanView, useAuth } from '../auth/AuthContext';
import { LogoutIcon } from './icons';
import { HotelNotificationBell } from './HotelNotificationBell';
import { NAV_ITEM_BY_PATH, NAV_SECTIONS, type NavItem, type NavSection } from '../nav';
import { landingPath } from '../lib/landing';
import { getCompanyProfile, getFiscalYears } from '../api/settings';
import { PERMISSION_FEATURES } from '../api/types';
import { AppFooter } from './AppFooter';
import { BranchSwitcher } from './BranchSwitcher';
import { IS_HOTEL, IS_CANTEEN, PRODUCT_NAME } from '../lib/edition';

function initials(name: string) {
  const parts = name.trim().split(/\s+/);
  return parts.slice(0, 2).map((p) => p[0]?.toUpperCase() ?? '').join('');
}

/** Recursively drops nav destinations the role cannot view; sections that end
 *  up empty are removed so a cashier-only role sees just Order/Billing. */
function visibleWithPermissions(
  sections: NavSection[],
  hasFeatureView: (feature: string) => boolean,
): NavSection[] {
  const canView = (item: NavItem) =>
    item.anyFeature ? item.anyFeature.some(hasFeatureView) : !item.feature || hasFeatureView(item.feature);
  return sections
    .map((section) => {
      const items: NavItem[] = [];
      for (const item of section.items) {
        const children = item.children?.filter((c) => canView(c)) ?? [];
        const selfVisible = item.to ? canView(item) : children.length > 0;
        if (selfVisible) items.push(item.children ? { ...item, children } : item);
      }
      return { ...section, items };
    })
    .filter((section) => section.items.length > 0);
}

export function AppShell({ title, subtitle, topbarExtra, topbarCenter, topbarMiddle, bare, noTopbar, noTitle, noFooter, titleClass, topbarClass, contentClass, children }: { title?: string; subtitle?: string; topbarExtra?: ReactNode; topbarCenter?: ReactNode; topbarMiddle?: ReactNode; bare?: boolean; noTopbar?: boolean; noTitle?: boolean; noFooter?: boolean; titleClass?: string; topbarClass?: string; contentClass?: string; children: ReactNode }) {
  const { session, logout, hasPermission } = useAuth();
  const location = useLocation();
  const navRef = useRef<HTMLDivElement>(null);
  const [openGroup, setOpenGroup] = useState<string | null>(null);
  const [openRect, setOpenRect] = useState<{ left: number; top: number } | null>(null);
  const [subRect, setSubRect] = useState<{ anchor: string; left: number; top: number } | null>(null);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [mobileGroup, setMobileGroup] = useState<string | null>(null);

  const landing = landingPath((f) => sessionCanView(session, f));
  const fiscalQuery = useQuery({ queryKey: ['fiscal-years'], queryFn: getFiscalYears });
  // Same cached key AppFooter already uses, so this costs no extra request. It
  // has to sit above the nav filtering below, which needs the tax type.
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: () => getCompanyProfile() });
  const fiscalYear = (fiscalQuery.data ?? []).find((f) => f.isCurrent)
    ?? (fiscalQuery.data ?? []).find((f) => f.isActiveNow)
    ?? null;

  let visible = visibleWithPermissions(NAV_SECTIONS, (feature) => hasPermission(feature, 'canView'));

  // Sections tagged with a module (Front Desk -> Hotel) show only when the role
  // canView ANY page feature in that module — the nav twin of RequireAuth's
  // `module` gate, so restaurant-only roles never see Hotel operations.
  visible = visible.filter(
    (section) =>
      !section.module
      || PERMISSION_FEATURES.some((f) => f.module === section.module && hasPermission(f.feature, 'canView')),
  );

  // The Tax (TDS) Register is a module-level toggle captured during Initial
  // Setup — hide it from the Reports dropdown when the company switched TDS off.
  if (session?.tdsEnabled === false) {
    visible = visible.map((section) =>
      section.name === 'Reports'
        ? {
            ...section,
            items: section.items.map((item) => item.children
              ? { ...item, children: item.children.filter((c) => c.to !== '/reports/vat/tax-register') }
              : item),
          }
        : section,
    );
  }

  // The Payroll & Workforce module toggle (set in Setup or Settings → Modules)
  // removes the whole Payroll section — plus the payroll reports under Reports —
  // from the navigation when the company switched it off.
  if (session?.payrollEnabled === false) {
    visible = visible
      .map((section) =>
        section.name === 'Reports'
          ? {
              ...section,
              items: section.items
                .map((item) => item.children
                  ? { ...item, children: item.children.filter((c) => !c.to?.startsWith('/reports/payroll/')) }
                  : item)
                .filter((item) => Boolean(item.to) || (item.children ?? []).length > 0),
            }
          : section,
      )
      .map((section) => (section.name === 'Payroll' ? { ...section, items: [] } : section))
      .filter((section) => section.items.length > 0);
  }

  // The Kitchen Display module switch (Settings -> Modules). Kitchen Display is a
  // flat item inside the POS section, so drop it by route -- the POS section has
  // other items and must stay. App.tsx guards the route itself.
  if (session?.kitchenDisplayEnabled === false) {
    visible = visible
      .map((section) =>
        section.name === 'POS'
          ? { ...section, items: section.items.filter((i) => i.to !== '/kitchen/display') }
          : section,
      )
      .filter((section) => section.items.length > 0);
  }

  // A PAN-registered canteen has no IRD VAT registers: drop the four VAT
  // entries from the Reports group. TDS / Materialized View / Audit Trail sit
  // in that same group and are unrelated, so they stay. Mirrors the catalog
  // filter in ReportsPage — nav and page must never disagree.
  if (IS_CANTEEN && profileQuery.data?.taxRegistrationType?.toLowerCase() === 'pan') {
    visible = visible.map((section) =>
      section.name === 'Reports'
        ? {
            ...section,
            items: section.items.map((item) =>
              item.children ? { ...item, children: item.children.filter((c) => !c.to?.startsWith('/reports/vat/vat-')) } : item,
            ),
          }
        : section,
    );
  }

  // Direct counter billing: the canteen build has no tables, so the table
  // master has nothing to manage — drop it from Masters. Nothing else links
  // to it there: the floor pickers only render under the DineIn order type,
  // which the canteen counter never selects (it opens on Takeaway).
  if (IS_CANTEEN) {
    visible = visible
      .map((section) =>
        section.name === 'Masters'
          ? { ...section, items: section.items.filter((i) => i.to !== '/masters/tables') }
          : section,
      )
      .filter((section) => section.items.length > 0);
  }

  // The POS edition ships no Hotel module. Hide its sections even when the
  // role holds the hotel permissions (they are seeded to Admin on both
  // editions), so a restaurant install never shows Front Desk or Hotel.
  if (!IS_HOTEL) {
    visible = visible.filter((section) => section.module !== 'Hotel' && section.name !== 'Hotel');
  }

  // The Website heading follows its Modules toggle (Settings → Modules →
  // Website): hidden the moment the company switches it off. Default on,
  // so while the profile is still loading the heading shows rather than
  // flashing away for the common case.
  visible = visible.filter(
    (section) => section.name !== 'Website' || profileQuery.data?.websiteEnabled !== false,
  );

  // Which section the current URL belongs to (exact nav lookup first, so
  // POS-owned routes like /kitchen/display still light up under POS).
  const navEntry = NAV_ITEM_BY_PATH[location.pathname];
  const current = (navEntry && visible.find((s) => s.name === navEntry.section))
    || visible.find((s) => location.pathname === s.path || location.pathname.startsWith(s.path + '/'));

  useEffect(() => {
    if (openGroup === null) return;
    const handler = (e: MouseEvent) => {
      if (navRef.current && !navRef.current.contains(e.target as Node)) {
        setOpenGroup(null);
        setSubRect(null);
      }
    };
    document.addEventListener('mousedown', handler);
    return () => document.removeEventListener('mousedown', handler);
  }, [openGroup]);

  function toggle(section: string, ev: { currentTarget: EventTarget & HTMLElement }) {
    const rect = ev.currentTarget.getBoundingClientRect();
    if (openGroup === section) {
      setOpenGroup(null);
      setSubRect(null);
    } else {
      setOpenGroup(section);
      setSubRect(null);
      setOpenRect({ left: Math.max(8, rect.left), top: rect.bottom + 8 });
    }
  }

  /** A top-nav section: a plain link when it has a single destination, else a
   *  dropdown trigger listing its sub-headings (with flyouts for grouped items),
   *  exactly like the MasterPOS top navigation. */
  function renderSection(section: NavSection) {
    if (section.items.length === 1 && section.items[0].to) {
      return (
        <NavLink
          key={section.name}
          to={section.items[0].to}
          className={({ isActive }) => `nav-trigger${isActive ? ' active' : ''}`}
          onClick={() => setOpenGroup(null)}
        >
          {section.name}
        </NavLink>
      );
    }
    const isOpen = openGroup === section.name;
    return (
      <div key={section.name} className="nav-dropdown">
        <button className={`nav-trigger${isOpen ? ' open' : ''}${current?.name === section.name ? ' active' : ''}`} onClick={(e) => toggle(section.name, e)}>
          {section.name}
        </button>
        {isOpen && openRect && (
          <div className="nav-dropdown-panel" style={{ position: 'fixed', left: openRect.left, top: openRect.top }}>
            <div className="nav-dropdown-heading">{section.name}</div>
            {section.items.map((item) =>
              item.to ? (
                <NavLink
                  key={item.to}
                  to={item.to}
                  className={({ isActive }) => `nav-dropdown-item${isActive ? ' active' : ''}`}
                  onClick={() => setOpenGroup(null)}
                >
                  {item.label}
                </NavLink>
              ) : (
                <div
                  key={item.label}
                  className="nav-dropdown-group"
                  onMouseEnter={(e) => {
                    if (subRect?.anchor !== item.label) {
                      const r = e.currentTarget.getBoundingClientRect();
                      const flyoutWidth = 206;
                      if (window.innerWidth - (r.right + 8) >= flyoutWidth) {
                        setSubRect({ anchor: item.label, left: r.right + 8, top: r.top });
                      } else {
                        setSubRect({ anchor: item.label, left: Math.max(8, r.left - flyoutWidth), top: r.top });
                      }
                    }
                  }}
                >
                  <span className="nav-dropdown-item nav-dropdown-trigger">
                    {item.label}
                    <svg width="7" height="10" viewBox="0 0 7 10" fill="none" style={{ marginLeft: 'auto' }}>
                      <path d="M1.5 1l4 4-4 4" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
                    </svg>
                  </span>
                  {subRect?.anchor === item.label && (
                    <div className="nav-flyout" style={{ left: subRect.left, top: subRect.top }}>
                      <div className="nav-dropdown-heading">{item.label}</div>
                      {item.children?.map((child) => (
                        <NavLink
                          key={child.to}
                          to={child.to!}
                          className={({ isActive }) => `nav-dropdown-item nav-dropdown-sub${isActive ? ' active' : ''}`}
                          onClick={() => setOpenGroup(null)}
                        >
                          {child.label}
                        </NavLink>
                      ))}
                    </div>
                  )}
                </div>
              )
            )}
          </div>
        )}
      </div>
    );
  }

  function go(handler?: () => void) {
    setMobileOpen(false);
    setMobileGroup(null);
    if (handler) handler();
  }

  // Front Desk + Hotel pages get the compact 36px title bar (the Purchase
  // Invoice title spec, user decision 12/15). Route-scoped in ONE place so
  // every current and future page under these sections matches without
  // remembering a prop. POS/other routes keep the standard 68px bar.
  const compactTitle =
    location.pathname.startsWith('/front-desk') || location.pathname.startsWith('/hotel');

  return (
    <div className="app">
      <header className="topbar-nav">
        <button className="hamburger" aria-label="Open menu" onClick={() => setMobileOpen((v) => !v)}>
          <svg width="20" height="14" viewBox="0 0 20 14" fill="none">
            <path d="M1 1h18M1 7h18M1 13h18" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
          </svg>
        </button>

        <div className="brand">
          <NavLink to={landing} className="brand-link" title="Home">
            <img className="brand-logo" src="/logo.png" alt={PRODUCT_NAME} draggable={false} />
            <div>
              <div className="brand-word">MPOS</div>
              <div className="brand-sub">{IS_CANTEEN ? 'Canteen Management Software' : IS_HOTEL ? 'Hotel Management Software' : 'Restaurant Management Software'}</div>
            </div>
          </NavLink>
        </div>

        <nav className="nav" ref={navRef}>
          {visible.map((section) => renderSection(section))}
        </nav>

        <div className="user-card">
          {/* The header outlet picker follows "Business has branches?"
              (Settings → Business): the footer already respected it, the
              header must too — a single-location company with the flag off
              gets no dead dropdown next to the FY chip. The component keeps
              its own ≤1-active-branch guard as the second line. */}
          {profileQuery.data?.hasBranches !== false && <BranchSwitcher />}
          {fiscalYear && <span className="chip" title="Current fiscal year">FY {fiscalYear.label}</span>}
          <div className="avatar">{session ? initials(session.fullName) : ''}</div>
          <div className="user-meta"><div className="user-name">{session?.fullName}</div></div>
          {IS_HOTEL && session && hasPermission('HotelFrontDesk', 'canView') ? <HotelNotificationBell /> : null}
          <button className="logout-btn" title="Sign out" onClick={logout}>
            <LogoutIcon />
          </button>
        </div>
      </header>

      {mobileOpen && (
        <div className="drawer-backdrop" onClick={() => go()}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-head">
              <div className="drawer-brand">
                <span>{session?.fullName}</span>
              </div>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => go()}>✕</button>
            </div>
            <div className="drawer-body">
              {visible.map((section) =>
                section.items.length === 1 && section.items[0].to ? (
                  <NavLink key={section.name} to={section.items[0].to} className={({ isActive }) => `drawer-link${isActive ? ' active' : ''}`} onClick={() => go()}>
                    {section.name}
                  </NavLink>
                ) : (
                  <div key={section.name} className="drawer-group">
                    <button className={`drawer-group-trigger${mobileGroup === section.name ? ' open' : ''}`} onClick={() => setMobileGroup((g) => (g === section.name ? null : section.name))}>
                      {section.name}
                    </button>
                    {mobileGroup === section.name && (
                      <div className="drawer-group-items">
                        {section.items.map((item) =>
                          item.to ? (
                            <NavLink key={item.to} to={item.to} className={({ isActive }) => `drawer-link${isActive ? ' active' : ''}`} onClick={() => go()}>
                              {item.label}
                            </NavLink>
                          ) : (
                            <div key={item.label} className="drawer-nested">
                              <div className="drawer-nested-heading">{item.label}</div>
                              {item.children?.map((child) => (
                                <NavLink key={child.to} to={child.to!} className={({ isActive }) => `drawer-link${isActive ? ' active' : ''}`} onClick={() => go()}>
                                  {child.label}
                                </NavLink>
                              ))}
                            </div>
                          )
                        )}
                      </div>
                    )}
                  </div>
                )
              )}
              <button className="drawer-link" style={{ color: 'var(--danger)' }} onClick={() => { logout(); go(); }}>
                Sign out
              </button>
            </div>
          </div>
        </div>
      )}

      <div className="main">
        {!bare && (!noTopbar || topbarCenter || topbarExtra || topbarMiddle) && (
          <div className={'topbar' + (compactTitle ? ' topbar-compact' : '') + (topbarClass ? ' ' + topbarClass : '')}>
            <div>
              {!noTopbar && !noTitle && <div className={'page-title' + (titleClass ? ' ' + titleClass : '')}>{title}</div>}
              {!noTopbar && subtitle && <div className="page-sub">{subtitle}</div>}
            </div>
            {topbarMiddle && <div className="topbar-middle">{topbarMiddle}</div>}
            <div className="topbar-right">
              {topbarCenter}
              {topbarExtra}
            </div>
          </div>
        )}

        {/* <main> landmark (QA UI-007): screen readers get a jump-to-content
            target and Lighthouse's landmark-one-main passes. Class-based
            styles are element-agnostic, so nothing else changes. */}
        <main className={'content' + (bare ? ' content--bare' : '') + (contentClass ? ' ' + contentClass : '')}>{children}</main>
      </div>

      {!bare && !noFooter && <AppFooter />}
    </div>
  );
}

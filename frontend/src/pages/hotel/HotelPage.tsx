import type { ReactNode } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { useAuth } from '../../auth/AuthContext';
import { NameLookupTab } from './NameLookupTab';
import { CurrenciesTab } from './CurrenciesTab';
import { ExchangeRateTab } from './ExchangeRateTab';
import { RoomTypesTab } from './RoomTypesTab';
import { RoomsTab } from './RoomsTab';
import { GuestCategoriesTab } from './GuestCategoriesTab';
import { GuestsTab } from './GuestsTab';
import { CancellationPoliciesTab } from './CancellationPoliciesTab';
import { BanquetTab } from './BanquetTab';
import { RatePlansTab } from './RatePlansTab';

interface HotelTab {
  label: string;
  slug: string;
  feature: string;
  render: () => ReactNode;
}

const ALL_TABS: HotelTab[] = [
  { label: 'Currencies', slug: 'currencies', feature: 'HotelCurrency', render: () => <CurrenciesTab /> },
  { label: 'Exchange Rates', slug: 'exchange-rates', feature: 'HotelCurrency', render: () => <ExchangeRateTab /> },
  { label: 'Room Types', slug: 'room-types', feature: 'HotelRoomType', render: () => <RoomTypesTab /> },
  { label: 'Rooms', slug: 'rooms', feature: 'HotelRoom', render: () => <RoomsTab /> },
  { label: 'Floors & Blocks', slug: 'floors', feature: 'HotelRoom', render: () => <NameLookupTab kind="Floor" placeholder="Ground Floor" /> },
  { label: 'Amenities', slug: 'amenities', feature: 'HotelRoomType', render: () => <NameLookupTab kind="Amenity" placeholder="Wi-Fi" /> },
  { label: 'Guest Categories', slug: 'guest-categories', feature: 'HotelGuestCategory', render: () => <GuestCategoriesTab /> },
  { label: 'Guests', slug: 'guests', feature: 'HotelGuest', render: () => <GuestsTab /> },
  { label: 'Rate Plans', slug: 'rate-plans', feature: 'HotelRatePlan', render: () => <RatePlansTab /> },
  { label: 'Cancellation Policies', slug: 'cancellation-policies', feature: 'HotelCancellationPolicy', render: () => <CancellationPoliciesTab /> },
  { label: 'Banquet', slug: 'banquet', feature: 'HotelBanquet', render: () => <BanquetTab /> },
];

export function HotelPage() {
  const { hasPermission } = useAuth();
  const { tab } = useParams<{ tab?: string }>();

  const allowed = ALL_TABS.filter((t) => hasPermission(t.feature, 'canView'));
  if (allowed.length === 0) {
    return (
      <AppShell title="Hotel" subtitle="Hotel setup">
        <div className="empty-state">Your role doesn&apos;t have access to any Hotel screens.</div>
      </AppShell>
    );
  }

  const current = allowed.find((t) => t.slug === tab) ?? allowed[0];
  if (current.slug !== tab) return <Navigate to={`/hotel/${current.slug}`} replace />;

  return (
    <AppShell title="Hotel" subtitle="Hotel setup — rooms, rates and policies">
      <div className="hms-page">{current.render()}</div>
    </AppShell>
  );
}

export default HotelPage;

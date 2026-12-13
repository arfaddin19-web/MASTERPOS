import { apiClient } from './client';

// ---------------------------------------------------------------------------
// Public booking engine (/book). Anonymous routes — the server re-validates
// everything; see MasterPOS.Api/Web/BookingIngestService.cs.
// ---------------------------------------------------------------------------

export interface PublicRoomTypeAvailability {
  roomTypeId: string;
  name: string;
  nightlyRate: number;
  available: number;
  totalRooms: number;
}

export interface PublicAvailability {
  fromDate: string;
  toDate: string;
  roomTypes: PublicRoomTypeAvailability[];
}

export interface PublicBookingRequest {
  guestName: string;
  phone: string;
  arrivalDate: string;
  departureDate: string;
  roomTypeId: string;
  rooms: number;
  adults: number;
  children: number;
}

export interface PublicBooking {
  reservationNumber: string;
  reservationId: string;
  arrivalDate: string;
  departureDate: string;
  nightlyRate: number;
}

export async function getBookingAvailability(from: string, to: string) {
  const { data } = await apiClient.get<PublicAvailability>('/booking/availability', { params: { from, to } });
  return data;
}

export async function placeBooking(body: PublicBookingRequest) {
  const { data } = await apiClient.post<PublicBooking>('/booking/reservations', body);
  return data;
}

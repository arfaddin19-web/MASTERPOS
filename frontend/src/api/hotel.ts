import { apiClient } from './client';

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 1 masters. Mirrors MasterPOS.Application/Hotel/HotelDtos.cs.
// Enum-valued fields travel as strings on the wire (the backend's convention —
// see HotelEnum in HotelMasterServices.cs), so they are typed as string unions
// here rather than numbers.
// ---------------------------------------------------------------------------

export interface CurrencyDto {
  id: string;
  code: string;
  name: string;
  symbol: string | null;
  decimalPlaces: number;
  isBaseCurrency: boolean;
  isActive: boolean;
}
export interface UpsertCurrencyRequest {
  code: string;
  name: string;
  symbol?: string | null;
  decimalPlaces: number;
  isBaseCurrency: boolean;
  isActive: boolean;
}

export interface ExchangeRateDto {
  id: string;
  currencyId: string;
  currencyCode: string;
  rateDate: string;
  publishedRate: number;
  marginPercent: number;
  appliedRate: number;
  rateSource: string;
}
export interface UpsertExchangeRateRequest {
  currencyId: string;
  rateDate: string;
  publishedRate: number;
  marginPercent: number;
  rateSource: string;
}

export interface AmenityDto {
  id: string;
  name: string;
  isActive: boolean;
}
export interface UpsertAmenityRequest {
  name: string;
  isActive: boolean;
}

export type BedType = 'Single' | 'Double' | 'Twin' | 'King';
export const BED_TYPES: BedType[] = ['Single', 'Double', 'Twin', 'King'];

export interface RoomTypeDto {
  id: string;
  name: string;
  shortCode: string | null;
  bedType: string;
  maxAdults: number;
  maxChildren: number;
  extraBedAllowed: boolean;
  description: string | null;
  revenueAccountId: string | null;
  isActive: boolean;
  amenityIds: string[];
}
export interface UpsertRoomTypeRequest {
  name: string;
  shortCode?: string | null;
  bedType: string;
  maxAdults: number;
  maxChildren: number;
  extraBedAllowed: boolean;
  description?: string | null;
  revenueAccountId?: string | null;
  isActive: boolean;
  amenityIds: string[];
}

export interface FloorBlockDto {
  id: string;
  name: string;
  isActive: boolean;
}
export interface UpsertFloorBlockRequest {
  name: string;
  isActive: boolean;
}

export interface RoomDto {
  id: string;
  roomNumber: string;
  roomTypeId: string;
  roomTypeName: string;
  floorBlockId: string | null;
  floorBlockName: string | null;
  isSmoking: boolean;
  notes: string | null;
  isActive: boolean;
}
export interface UpsertRoomRequest {
  roomNumber: string;
  roomTypeId: string;
  floorBlockId?: string | null;
  isSmoking: boolean;
  notes?: string | null;
  isActive: boolean;
}
export interface GenerateRoomsRequest {
  fromNumber: number;
  toNumber: number;
  roomTypeId: string;
  floorBlockId?: string | null;
  prefix?: string | null;
}

export interface GuestCategoryDto {
  id: string;
  name: string;
  /** Preset code (DOMESTIC / SAARC / INTERNATIONAL) or null for hand-made. */
  code: string | null;
  currencyId: string;
  currencyCode: string;
  isActive: boolean;
}
export interface UpsertGuestCategoryRequest {
  name: string;
  /** Optional preset code — normally left null; presets stamps it. */
  code?: string | null;
  currencyId: string;
  isActive: boolean;
}

export type MealPlan = 'EP' | 'CP' | 'MAP' | 'AP';
// Must match Domain/Common/Enums.cs MealPlan { EP, CP, MAP, AP } — the server
// rejects anything else ("Unknown meal plan 'MA'"), so MA/P must never appear.
export const MEAL_PLANS: MealPlan[] = ['EP', 'CP', 'MAP', 'AP'];

export type FreeCancelUnit = 'Days' | 'Hours';
export const FREE_CANCEL_UNITS: FreeCancelUnit[] = ['Days', 'Hours'];

export type CancellationChargeType = 'None' | 'FirstNight' | 'PercentOfStay' | 'FixedAmount';
export const CANCELLATION_CHARGE_TYPES: CancellationChargeType[] = ['None', 'FirstNight', 'PercentOfStay', 'FixedAmount'];

export interface CancellationPolicyDto {
  id: string;
  name: string;
  freeCancelUnit: string;
  freeCancelValue: number;
  lateChargeType: string;
  lateChargeValue: number | null;
  noShowChargeType: string;
  noShowChargeValue: number | null;
  isDefault: boolean;
  isActive: boolean;
}
export interface UpsertCancellationPolicyRequest {
  name: string;
  freeCancelUnit: string;
  freeCancelValue: number;
  lateChargeType: string;
  lateChargeValue?: number | null;
  noShowChargeType: string;
  noShowChargeValue?: number | null;
  isDefault: boolean;
  isActive: boolean;
}

export interface RatePlanRateDto {
  roomTypeId: string;
  roomTypeName: string;
  nightlyRate: number;
}
export interface RatePlanDto {
  id: string;
  name: string;
  mealPlan: string;
  guestCategoryId: string;
  guestCategoryName: string;
  guestCategoryCurrencyCode: string;
  validFrom: string | null;
  validTo: string | null;
  applicableDaysMask: number;
  cancellationPolicyId: string | null;
  cancellationPolicyName: string | null;
  companyName: string | null;
  priority: number;
  taxInclusive: boolean;
  isDefault: boolean;
  isActive: boolean;
  rates: RatePlanRateDto[];
}
export interface RatePlanRateInput {
  roomTypeId: string;
  nightlyRate: number;
}
export interface UpsertRatePlanRequest {
  name: string;
  mealPlan: string;
  guestCategoryId: string;
  validFrom?: string | null;
  validTo?: string | null;
  applicableDaysMask: number;
  cancellationPolicyId?: string | null;
  companyName?: string | null;
  priority: number;
  taxInclusive: boolean;
  isDefault: boolean;
  isActive: boolean;
  rates: RatePlanRateInput[];
}

// ---- Currencies -----------------------------------------------------------
export async function listCurrencies(activeOnly = false) {
  const { data } = await apiClient.get<CurrencyDto[]>('/hotel/currencies', { params: { activeOnly } });
  return data;
}
export async function createCurrency(body: UpsertCurrencyRequest) {
  const { data } = await apiClient.post<CurrencyDto>('/hotel/currencies', body);
  return data;
}
export async function updateCurrency(id: string, body: UpsertCurrencyRequest) {
  const { data } = await apiClient.put<CurrencyDto>(`/hotel/currencies/${id}`, body);
  return data;
}
export async function setCurrencyActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<CurrencyDto>(`/hotel/currencies/${id}/active`, { isActive });
  return data;
}

// ---- Exchange rates -------------------------------------------------------
export async function listExchangeRates(currencyId?: string) {
  const { data } = await apiClient.get<ExchangeRateDto[]>('/hotel/exchange-rates', { params: { currencyId } });
  return data;
}
export async function upsertExchangeRate(body: UpsertExchangeRateRequest) {
  const { data } = await apiClient.post<ExchangeRateDto>('/hotel/exchange-rates', body);
  return data;
}
export async function deleteExchangeRate(id: string) {
  await apiClient.delete(`/hotel/exchange-rates/${id}`);
}

// ---- Amenities ------------------------------------------------------------
export async function listAmenities(activeOnly = false) {
  const { data } = await apiClient.get<AmenityDto[]>('/hotel/amenities', { params: { activeOnly } });
  return data;
}
export async function createAmenity(body: UpsertAmenityRequest) {
  const { data } = await apiClient.post<AmenityDto>('/hotel/amenities', body);
  return data;
}
export async function updateAmenity(id: string, body: UpsertAmenityRequest) {
  const { data } = await apiClient.put<AmenityDto>(`/hotel/amenities/${id}`, body);
  return data;
}
export async function setAmenityActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<AmenityDto>(`/hotel/amenities/${id}/active`, { isActive });
  return data;
}

// ---- Room types -----------------------------------------------------------
export async function listRoomTypes(activeOnly = false) {
  const { data } = await apiClient.get<RoomTypeDto[]>('/hotel/room-types', { params: { activeOnly } });
  return data;
}
export async function createRoomType(body: UpsertRoomTypeRequest) {
  const { data } = await apiClient.post<RoomTypeDto>('/hotel/room-types', body);
  return data;
}
export async function updateRoomType(id: string, body: UpsertRoomTypeRequest) {
  const { data } = await apiClient.put<RoomTypeDto>(`/hotel/room-types/${id}`, body);
  return data;
}
export async function setRoomTypeActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<RoomTypeDto>(`/hotel/room-types/${id}/active`, { isActive });
  return data;
}

// ---- Floor / blocks -------------------------------------------------------
export async function listFloorBlocks(activeOnly = false) {
  const { data } = await apiClient.get<FloorBlockDto[]>('/hotel/floor-blocks', { params: { activeOnly } });
  return data;
}
export async function createFloorBlock(body: UpsertFloorBlockRequest) {
  const { data } = await apiClient.post<FloorBlockDto>('/hotel/floor-blocks', body);
  return data;
}
export async function updateFloorBlock(id: string, body: UpsertFloorBlockRequest) {
  const { data } = await apiClient.put<FloorBlockDto>(`/hotel/floor-blocks/${id}`, body);
  return data;
}
export async function setFloorBlockActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<FloorBlockDto>(`/hotel/floor-blocks/${id}/active`, { isActive });
  return data;
}

// ---- Rooms ----------------------------------------------------------------
export async function listRooms(params?: { roomTypeId?: string; floorBlockId?: string; activeOnly?: boolean }) {
  const { data } = await apiClient.get<RoomDto[]>('/hotel/rooms', { params });
  return data;
}
export async function createRoom(body: UpsertRoomRequest) {
  const { data } = await apiClient.post<RoomDto>('/hotel/rooms', body);
  return data;
}
export async function updateRoom(id: string, body: UpsertRoomRequest) {
  const { data } = await apiClient.put<RoomDto>(`/hotel/rooms/${id}`, body);
  return data;
}
export async function generateRooms(body: GenerateRoomsRequest) {
  const { data } = await apiClient.post<{ roomsCreated: number }>('/hotel/rooms/generate', body);
  return data.roomsCreated;
}

// ---- Guest categories -----------------------------------------------------
export async function listGuestCategories(activeOnly = false) {
  const { data } = await apiClient.get<GuestCategoryDto[]>('/hotel/guest-categories', { params: { activeOnly } });
  return data;
}
export async function createGuestCategory(body: UpsertGuestCategoryRequest) {
  const { data } = await apiClient.post<GuestCategoryDto>('/hotel/guest-categories', body);
  return data;
}
export async function updateGuestCategory(id: string, body: UpsertGuestCategoryRequest) {
  const { data } = await apiClient.put<GuestCategoryDto>(`/hotel/guest-categories/${id}`, body);
  return data;
}
export async function setGuestCategoryActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<GuestCategoryDto>(`/hotel/guest-categories/${id}/active`, { isActive });
  return data;
}
/** Seeds DOMESTIC/SAARC/INTERNATIONAL idempotently; returns the full list. */
export async function createGuestCategoryPresets() {
  const { data } = await apiClient.post<GuestCategoryDto[]>('/hotel/guest-categories/presets');
  return data;
}

// ---- Cancellation policies ------------------------------------------------
export async function listCancellationPolicies(activeOnly = false) {
  const { data } = await apiClient.get<CancellationPolicyDto[]>('/hotel/cancellation-policies', { params: { activeOnly } });
  return data;
}
export async function createCancellationPolicy(body: UpsertCancellationPolicyRequest) {
  const { data } = await apiClient.post<CancellationPolicyDto>('/hotel/cancellation-policies', body);
  return data;
}
export async function updateCancellationPolicy(id: string, body: UpsertCancellationPolicyRequest) {
  const { data } = await apiClient.put<CancellationPolicyDto>(`/hotel/cancellation-policies/${id}`, body);
  return data;
}
export async function setCancellationPolicyActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<CancellationPolicyDto>(`/hotel/cancellation-policies/${id}/active`, { isActive });
  return data;
}

// ---- Rate plans -----------------------------------------------------------
export async function listRatePlans(activeOnly = false) {
  const { data } = await apiClient.get<RatePlanDto[]>('/hotel/rate-plans', { params: { activeOnly } });
  return data;
}
export async function createRatePlan(body: UpsertRatePlanRequest) {
  const { data } = await apiClient.post<RatePlanDto>('/hotel/rate-plans', body);
  return data;
}
export async function updateRatePlan(id: string, body: UpsertRatePlanRequest) {
  const { data } = await apiClient.put<RatePlanDto>(`/hotel/rate-plans/${id}`, body);
  return data;
}
export async function setRatePlanActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<RatePlanDto>(`/hotel/rate-plans/${id}/active`, { isActive });
  return data;
}

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 2 — Front Desk. Mirrors FrontDeskDtos.cs.
// ---------------------------------------------------------------------------

export type GuestIdType = 'Passport' | 'NationalId' | 'DrivingLicense' | 'Other';
export const GUEST_ID_TYPES: GuestIdType[] = ['Passport', 'NationalId', 'DrivingLicense', 'Other'];

export interface GuestDto {
  id: string;
  guestName: string;
  phone: string;
  email: string | null;
  nationality: string | null;
  city: string | null;
  dateOfBirth: string | null;
  idType: string | null;
  idNumber: string | null;
  visaType: string | null;
  visaNumber: string | null;
  visaExpiry: string | null;
  company: string | null;
  isVip: boolean;
  isDoNotRent: boolean;
  doNotRentReason: string | null;
  preferences: string | null;
  loyaltyPoints: number;
  isActive: boolean;
}
export interface UpsertGuestRequest {
  guestName: string;
  phone: string;
  email?: string | null;
  nationality?: string | null;
  city?: string | null;
  dateOfBirth?: string | null;
  idType?: string | null;
  idNumber?: string | null;
  visaType?: string | null;
  visaNumber?: string | null;
  visaExpiry?: string | null;
  company?: string | null;
  isVip: boolean;
  isDoNotRent: boolean;
  doNotRentReason?: string | null;
  preferences?: string | null;
  loyaltyPoints: number;
  isActive: boolean;
}

export type ReservationSource = 'WalkIn' | 'Phone' | 'Online' | 'Agent' | 'Other';
export const RESERVATION_SOURCES: ReservationSource[] = ['WalkIn', 'Phone', 'Online', 'Agent', 'Other'];

export type ReservationStatus = 'Tentative' | 'Confirmed' | 'CheckedIn' | 'CheckedOut' | 'Cancelled' | 'NoShow';
export const RESERVATION_STATUSES: ReservationStatus[] = ['Tentative', 'Confirmed', 'CheckedIn', 'CheckedOut', 'Cancelled', 'NoShow'];

export type RoomOccupancyStatus = 'Vacant' | 'Occupied' | 'OutOfOrder';
export const ROOM_OCCUPANCY_STATUSES: RoomOccupancyStatus[] = ['Vacant', 'Occupied', 'OutOfOrder'];

export type RoomHousekeepingStatus = 'Clean' | 'Dirty' | 'Inspected';
export const ROOM_HOUSEKEEPING_STATUSES: RoomHousekeepingStatus[] = ['Clean', 'Dirty', 'Inspected'];

export interface ReservationRoomDto {
  id: string;
  roomTypeId: string;
  roomTypeName: string;
  roomId: string | null;
  roomNumber: string | null;
  nightlyRate: number;
}
export interface ReservationDto {
  id: string;
  reservationNumber: string;
  guestId: string;
  guestName: string;
  guestCategoryId: string | null;
  guestCategoryName: string | null;
  ratePlanId: string | null;
  ratePlanName: string | null;
  arrivalDate: string;
  departureDate: string;
  nights: number;
  adults: number;
  children: number;
  source: string;
  status: string;
  companyOrAgent: string | null;
  advanceAmount: number;
  /** Fee priced when the booking was cancelled/no-showed (0 = free) — what is
   *  owed, collected separately against the booking. */
  cancellationFeeAmount: number;
  currencyId: string | null;
  specialRequests: string | null;
  notes: string | null;
  holdUntilUtc: string | null;
  stayId: string | null;
  rooms: ReservationRoomDto[];
}
export interface ReservationRoomInput {
  roomTypeId: string;
  nightlyRate: number;
}
export interface UpsertReservationRequest {
  guestId: string;
  guestCategoryId?: string | null;
  ratePlanId?: string | null;
  arrivalDate: string;
  departureDate: string;
  adults: number;
  children: number;
  source: string;
  status: string;
  companyOrAgent?: string | null;
  advanceAmount: number;
  currencyId?: string | null;
  specialRequests?: string | null;
  notes?: string | null;
  rooms: ReservationRoomInput[];
}
export interface SetReservationStatusRequest {
  status: string;
}

export interface RoomStayDto {
  id: string;
  roomId: string;
  roomNumber: string;
  guestId: string;
  guestName: string;
  checkInAtUtc: string;
  expectedCheckOut: string;
  checkOutAtUtc: string | null;
  status: string;
}
export interface CheckInRequest {
  reservationId?: string | null;
  reservationRoomId?: string | null;
  roomId: string;
  guestId: string;
  guestName?: string | null;
  expectedCheckOut: string;
}

export interface RoomBoardRowDto {
  roomId: string;
  roomNumber: string;
  roomTypeId: string;
  roomTypeName: string;
  floorBlockName: string | null;
  occupancy: string;
  housekeeping: string;
  currentStayId: string | null;
  guestName: string | null;
  expectedCheckOut: string | null;
  dueOut: boolean;
  notes: string | null;
}

export interface HousekeepingUpdateRequest {
  occupancy?: string | null;
  housekeeping?: string | null;
  notes?: string | null;
}

export interface NightAuditDto {
  businessDate: string;
  nextBusinessDate: string;
  lastRunAtUtc: string | null;
  inHouse: number;
  arrivalsDue: number;
  departuresDue: number;
  dirtyRooms: number;
  pendingItems: number;
  roomChargeCount: number;
  roomChargeAmount: number;
  lastNotes: string | null;
}
export interface RunNightAuditRequest {
  notes?: string | null;
}

// ---- Guests ---------------------------------------------------------------
export async function listGuests(params?: { search?: string; activeOnly?: boolean }) {
  const { data } = await apiClient.get<GuestDto[]>('/hotel/guests', { params });
  return data;
}
export async function getGuest(id: string) {
  const { data } = await apiClient.get<GuestDto>(`/hotel/guests/${id}`);
  return data;
}
export async function createGuest(body: UpsertGuestRequest) {
  const { data } = await apiClient.post<GuestDto>('/hotel/guests', body);
  return data;
}
export async function updateGuest(id: string, body: UpsertGuestRequest) {
  const { data } = await apiClient.put<GuestDto>(`/hotel/guests/${id}`, body);
  return data;
}

export interface GuestHistoryDto {
  stays: number;
  lastStayDate: string | null;
  lastStayRoomType: string | null;
  totalSpent: number;
  currencyCode: string;
}
export async function getGuestHistory(id: string) {
  const { data } = await apiClient.get<GuestHistoryDto>(`/hotel/guests/${id}/history`);
  return data;
}

// ---- Reservations ---------------------------------------------------------
export async function listReservations(params?: { from?: string; to?: string; status?: string }) {
  const { data } = await apiClient.get<ReservationDto[]>('/hotel/reservations', { params });
  return data;
}
export async function getReservation(id: string) {
  const { data } = await apiClient.get<ReservationDto>(`/hotel/reservations/${id}`);
  return data;
}
export async function createReservation(body: UpsertReservationRequest) {
  const { data } = await apiClient.post<ReservationDto>('/hotel/reservations', body);
  return data;
}
export async function updateReservation(id: string, body: UpsertReservationRequest) {
  const { data } = await apiClient.put<ReservationDto>(`/hotel/reservations/${id}`, body);
  return data;
}
export async function setReservationStatus(id: string, status: string) {
  const { data } = await apiClient.patch<ReservationDto>(`/hotel/reservations/${id}/status`, { status });
  return data;
}
/** Zeroes a priced cancellation/no-show fee — the reason is mandatory. */
export async function waiveCancellationFee(id: string, reason: string) {
  const { data } = await apiClient.patch<ReservationDto>(`/hotel/reservations/${id}/waive-fee`, { reason });
  return data;
}

// ---- Advances (deposit taken against a booking before arrival) ------------
export interface ReservationPaymentDto {
  id: string;
  paymentMode: string;
  amount: number;
  reference: string | null;
  notes: string | null;
  receivedAtUtc: string;
}
export interface AddReservationAdvanceRequest {
  paymentMode: string;
  amount: number;
  reference?: string | null;
  notes?: string | null;
}
export async function listReservationAdvances(id: string) {
  const { data } = await apiClient.get<ReservationPaymentDto[]>(`/hotel/reservations/${id}/advances`);
  return data;
}
export async function addReservationAdvance(id: string, body: AddReservationAdvanceRequest) {
  const { data } = await apiClient.post<ReservationDto>(`/hotel/reservations/${id}/advances`, body);
  return data;
}
export async function removeReservationAdvance(id: string, paymentId: string) {
  const { data } = await apiClient.delete<ReservationDto>(`/hotel/reservations/${id}/advances/${paymentId}`);
  return data;
}

// ---- Front desk -----------------------------------------------------------
export async function getRoomBoard() {
  const { data } = await apiClient.get<RoomBoardRowDto[]>('/hotel/front-desk/room-board');
  return data;
}
export async function listStays(inHouseOnly = true) {
  const { data } = await apiClient.get<RoomStayDto[]>('/hotel/front-desk/stays', { params: { inHouseOnly } });
  return data;
}
export async function listArrivals(date?: string) {
  const { data } = await apiClient.get<ReservationDto[]>('/hotel/front-desk/arrivals', { params: { date } });
  return data;
}
export async function checkIn(body: CheckInRequest) {
  const { data } = await apiClient.post<RoomStayDto>('/hotel/front-desk/check-in', body);
  return data;
}
export async function checkOut(stayId: string) {
  const { data } = await apiClient.post<RoomStayDto>(`/hotel/front-desk/stays/${stayId}/check-out`);
  return data;
}

// ---- Housekeeping ---------------------------------------------------------
export async function setRoomHousekeepingStatus(roomId: string, body: HousekeepingUpdateRequest) {
  const { data } = await apiClient.patch<RoomBoardRowDto>(`/hotel/housekeeping/rooms/${roomId}`, body);
  return data;
}

// ---- Night audit ----------------------------------------------------------
export async function getNightAudit() {
  const { data } = await apiClient.get<NightAuditDto>('/hotel/night-audit');
  return data;
}
export async function runNightAudit(body: RunNightAuditRequest) {
  const { data } = await apiClient.post<NightAuditDto>('/hotel/night-audit/run', body);
  return data;
}
/** Undoes the most recent audit — reverses its room charges and rolls the
 *  business date back so the audit can be run again. */
export async function reopenNightAudit(reason: string) {
  const { data } = await apiClient.post<NightAuditDto>('/hotel/night-audit/reopen', { reason });
  return data;
}

// ---------------------------------------------------------------------------
// Hotel / HMS — Reports. Mirrors HotelReportDtos.cs.
// ---------------------------------------------------------------------------

export interface OccupancyRowDto {
  date: string;
  availableRooms: number;
  occupiedRooms: number;
  occupancyPercent: number;
  roomRevenue: number;
  adr: number;
  revPar: number;
}
export interface OccupancyReportDto {
  fromDate: string;
  toDate: string;
  totalAvailableRoomNights: number;
  totalOccupiedRoomNights: number;
  averageOccupancyPercent: number;
  totalRoomRevenue: number;
  adr: number;
  revPar: number;
  rows: OccupancyRowDto[];
}

export interface ReservationReportRowDto {
  reservationNumber: string;
  guestName: string;
  arrivalDate: string;
  departureDate: string;
  nights: number;
  rooms: number;
  status: string;
  source: string;
  companyOrAgent: string | null;
}
export interface ArrivalsDeparturesReportDto {
  fromDate: string;
  toDate: string;
  arrivalCount: number;
  departureCount: number;
  arrivals: ReservationReportRowDto[];
  departures: ReservationReportRowDto[];
}

export interface InHouseRowDto {
  roomNumber: string;
  roomTypeName: string;
  guestName: string;
  checkInAtUtc: string;
  expectedCheckOut: string;
  nights: number;
}

export interface ForeignGuestRowDto {
  guestName: string;
  nationality: string | null;
  idType: string | null;
  idNumber: string | null;
  visaType: string | null;
  visaNumber: string | null;
  visaExpiry: string | null;
  phone: string;
  company: string | null;
}

export interface DepartmentRevenueRowDto {
  department: string;
  netRevenue: number;
  vat: number;
  grossRevenue: number;
}
export interface RevenueDepartmentReportDto {
  fromDate: string;
  toDate: string;
  vatRate: number;
  totalNetRevenue: number;
  totalVat: number;
  totalGrossRevenue: number;
  rows: DepartmentRevenueRowDto[];
}

export interface CancellationRowDto {
  reservationNumber: string;
  guestName: string;
  arrivalDate: string;
  departureDate: string;
  status: string;
  source: string;
  companyOrAgent: string | null;
  rooms: number;
}
export interface CancellationReportDto {
  fromDate: string;
  toDate: string;
  count: number;
  rows: CancellationRowDto[];
}

export interface HotelVatSummaryDto {
  fromDate: string;
  toDate: string;
  vatRate: number;
  roomNet: number;
  roomVat: number;
  restaurantNet: number;
  restaurantVat: number;
  folioNet: number;
  folioVat: number;
  totalNet: number;
  totalVat: number;
}

export interface RoomTypeAvailabilityDto {
  roomTypeId: string;
  roomTypeName: string;
  totalRooms: number;
  booked: number;
  outOfOrder: number;
  available: number;
}
/** Worst-night availability per room type for a date range (review F11). */
export async function getRoomTypeAvailability(from: string, to: string) {
  const { data } = await apiClient.get<RoomTypeAvailabilityDto[]>('/hotel/front-desk/availability', { params: { from, to } });
  return data;
}
/** Stay change: push the expected check-out out (keeps the booking in step). */
export async function extendRoomStay(stayId: string, expectedCheckOut: string) {
  const { data } = await apiClient.post<RoomStayDto>(`/hotel/front-desk/stays/${stayId}/extend`, { expectedCheckOut });
  return data;
}
/** Stay change: move the in-house guest to another vacant, clean room. */
export async function moveRoomStay(stayId: string, roomId: string) {
  const { data } = await apiClient.post<RoomStayDto>(`/hotel/front-desk/stays/${stayId}/move`, { roomId });
  return data;
}

export async function getOccupancyReport(from: string, to: string) {
  const { data } = await apiClient.get<OccupancyReportDto>('/hotel/reports/occupancy', { params: { from, to } });
  return data;
}
export async function getArrivalsDeparturesReport(from: string, to: string) {
  const { data } = await apiClient.get<ArrivalsDeparturesReportDto>('/hotel/reports/arrivals-departures', { params: { from, to } });
  return data;
}
export async function getInHouseReport() {
  const { data } = await apiClient.get<InHouseRowDto[]>('/hotel/reports/in-house');
  return data;
}
export async function getForeignGuestsReport(from?: string, to?: string) {
  const { data } = await apiClient.get<ForeignGuestRowDto[]>('/hotel/reports/foreign-guests', { params: { from, to } });
  return data;
}
export async function getRevenueDepartmentReport(from: string, to: string, vatRate = 13) {
  const { data } = await apiClient.get<RevenueDepartmentReportDto>('/hotel/reports/revenue-department', { params: { from, to, vatRate } });
  return data;
}
export async function getCancellationsReport(from: string, to: string) {
  const { data } = await apiClient.get<CancellationReportDto>('/hotel/reports/cancellations', { params: { from, to } });
  return data;
}
export async function getHotelVatSummary(from: string, to: string, vatRate = 13) {
  const { data } = await apiClient.get<HotelVatSummaryDto>('/hotel/reports/vat-summary', { params: { from, to, vatRate } });
  return data;
}

// ---------------------------------------------------------------------------
// Hotel / HMS — Folio (guest bill). Mirrors FolioDtos.cs.
// ---------------------------------------------------------------------------

export type FolioChargeType = 'Room' | 'Restaurant' | 'Laundry' | 'Service' | 'Other';
export const FOLIO_CHARGE_TYPES: FolioChargeType[] = ['Room', 'Restaurant', 'Laundry', 'Service', 'Other'];

export type FolioPaymentMode = 'Cash' | 'Card' | 'Qr' | 'Company' | 'Bank' | 'Other';
export const FOLIO_PAYMENT_MODES: FolioPaymentMode[] = ['Cash', 'Card', 'Qr', 'Company', 'Bank', 'Other'];
export const FOLIO_PAYMENT_MODE_LABELS: Record<FolioPaymentMode, string> = {
  Cash: 'Cash',
  Card: 'Card',
  Qr: 'FonePay QR',
  Company: 'Credit to company',
  Bank: 'Bank transfer',
  Other: 'Other',
};

export interface FolioChargeDto {
  id: string;
  chargeType: string;
  description: string;
  quantity: number;
  unitPrice: number;
  amount: number;
  businessDate: string | null;
  sourceOrderId: string | null;
  /** The charge this row reverses (null on an original posting). */
  sourceChargeId: string | null;
  postedAtUtc: string;
}
export interface FolioPaymentDto {
  id: string;
  paymentMode: string;
  amount: number;
  reference: string | null;
  receivedAtUtc: string;
  notes: string | null;
  /** The payment this row refunds (null on an original receipt). */
  refundOfPaymentId: string | null;
}
export interface FolioDto {
  id: string;
  roomStayId: string;
  guestId: string;
  guestName: string;
  roomNumber: string;
  roomTypeName: string;
  checkInDate: string | null;
  expectedCheckOut: string | null;
  nightlyRate: number;
  status: string;
  openedAtUtc: string;
  settledAtUtc: string | null;
  advanceAmount: number;
  totalCharges: number;
  paymentsTotal: number;
  totalPaid: number;
  balance: number;
  /** Company's service-charge % (0 = off). */
  serviceChargePercent: number;
  /** Service charge not yet posted as a line — already inside
   *  totalCharges/balance; drops to 0 once the real line exists. */
  serviceChargeAdjustment: number;
  /** Settle must confirm the minibar was checked. */
  minibarCheckRequired: boolean;
  /** The shared group bill this folio belongs to, if any. */
  masterFolioId: string | null;
  masterFolioName: string | null;
  charges: FolioChargeDto[];
  payments: FolioPaymentDto[];
}
export interface FolioSummaryDto {
  id: string;
  roomStayId: string;
  roomNumber: string;
  guestName: string;
  status: string;
  masterFolioId: string | null;
  totalCharges: number;
  totalPaid: number;
  balance: number;
  openedAtUtc: string;
}
export interface PostFolioChargeRequest {
  chargeType?: string | null;
  description: string;
  quantity: number;
  unitPrice: number;
  businessDate?: string | null;
  sourceOrderId?: string | null;
}
export interface AddFolioPaymentRequest {
  paymentMode?: string | null;
  amount: number;
  reference?: string | null;
  notes?: string | null;
  /** Required when paymentMode is "Company" — the city-ledger account. */
  companyPartyId?: string | null;
}
export interface SettleFolioRequest {
  paymentMode?: string | null;
  amount: number;
  reference?: string | null;
  notes?: string | null;
  /** Required when the company has the minibar check on. */
  minibarChecked?: boolean;
  /** Required when paymentMode is "Company" — the city-ledger account. */
  companyPartyId?: string | null;
}

export async function listFolios(status?: string) {
  const { data } = await apiClient.get<FolioSummaryDto[]>('/hotel/folios', { params: { status } });
  return data;
}
export async function getFolioForStay(stayId: string) {
  const { data } = await apiClient.get<FolioDto>(`/hotel/folios/stay/${stayId}`);
  return data;
}
export async function postFolioCharge(id: string, body: PostFolioChargeRequest) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${id}/charges`, body);
  return data;
}
export async function addFolioPayment(id: string, body: AddFolioPaymentRequest) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${id}/payments`, body);
  return data;
}
export async function settleFolio(id: string, body: SettleFolioRequest) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${id}/settle`, body);
  return data;
}

// ---- Corrections (every one posts the opposite row, never deletes) ---------
export async function voidFolioCharge(folioId: string, chargeId: string, reason: string) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${folioId}/charges/${chargeId}/void`, { reason });
  return data;
}
export async function refundFolioPayment(folioId: string, paymentId: string, reason: string) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${folioId}/payments/${paymentId}/refund`, { reason });
  return data;
}
export async function voidFolio(folioId: string, reason: string) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${folioId}/void`, { reason });
  return data;
}
/** Pays back a bill's excess credit (paid > charged) — reason mandatory. */
export async function refundFolioExcess(folioId: string, reason: string, paymentMode?: string, companyPartyId?: string | null) {
  const { data } = await apiClient.post<FolioDto>(`/hotel/folios/${folioId}/refund-excess`, { reason, paymentMode, companyPartyId });
  return data;
}

// ---- City ledger (corporate accounts) -------------------------------------
export interface CityLedgerRowDto {
  partyId: string;
  partyName: string;
  charged: number;
  received: number;
  outstanding: number;
}
export interface CityLedgerEntryDto {
  atUtc: string;
  kind: 'Charged' | 'Received';
  amount: number;
  paymentMode: string | null;
  reference: string | null;
  roomNumber: string | null;
}
export async function getCityLedger() {
  const { data } = await apiClient.get<CityLedgerRowDto[]>('/hotel/city-ledger');
  return data;
}
export async function getCityLedgerEntries(partyId: string) {
  const { data } = await apiClient.get<CityLedgerEntryDto[]>(`/hotel/city-ledger/${partyId}/entries`);
  return data;
}
export async function addCityLedgerReceipt(
  partyId: string,
  body: { amount: number; paymentMode: string; reference?: string | null; notes?: string | null },
) {
  const { data } = await apiClient.post<CityLedgerRowDto>(`/hotel/city-ledger/${partyId}/receipts`, body);
  return data;
}

// ---- Banquet (halls, packages, event bookings) ---------------------------
export interface BanquetHallDto {
  id: string;
  name: string;
  capacity: number;
  location: string | null;
  notes: string | null;
  isActive: boolean;
}
export interface UpsertBanquetHallRequest {
  name: string;
  capacity: number;
  location?: string | null;
  notes?: string | null;
  isActive: boolean;
}
export interface BanquetPackageDto {
  id: string;
  name: string;
  description: string | null;
  price: number;
  isActive: boolean;
}
export interface UpsertBanquetPackageRequest {
  name: string;
  description?: string | null;
  price: number;
  isActive: boolean;
}
export interface BanquetBookingDto {
  id: string;
  banquetHallId: string;
  hallName: string;
  banquetPackageId: string | null;
  packageName: string | null;
  eventName: string;
  customerName: string;
  phone: string;
  partyId: string | null;
  eventDate: string;
  startTime: string | null;
  endTime: string | null;
  expectedPax: number;
  status: 'Booked' | 'Confirmed' | 'Completed' | 'Cancelled';
  rate: number;
  advanceAmount: number;
  notes: string | null;
  createdAtUtc: string;
}
export interface UpsertBanquetBookingRequest {
  banquethallId?: never;
  banquetHallId: string;
  banquetPackageId?: string | null;
  eventName: string;
  customerName: string;
  phone: string;
  partyId?: string | null;
  eventDate: string;
  startTime?: string | null;
  endTime?: string | null;
  expectedPax: number;
  rate: number;
  advanceAmount: number;
  notes?: string | null;
}

export async function listBanquetHalls(activeOnly = true) {
  const { data } = await apiClient.get<BanquetHallDto[]>('/hotel/banquet/halls', { params: { activeOnly } });
  return data;
}
export async function createBanquetHall(body: UpsertBanquetHallRequest) {
  const { data } = await apiClient.post<BanquetHallDto>('/hotel/banquet/halls', body);
  return data;
}
export async function updateBanquetHall(id: string, body: UpsertBanquetHallRequest) {
  const { data } = await apiClient.put<BanquetHallDto>(`/hotel/banquet/halls/${id}`, body);
  return data;
}
export async function setBanquetHallActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<BanquetHallDto>(`/hotel/banquet/halls/${id}/active`, { isActive });
  return data;
}
export async function listBanquetPackages(activeOnly = true) {
  const { data } = await apiClient.get<BanquetPackageDto[]>('/hotel/banquet/packages', { params: { activeOnly } });
  return data;
}
export async function createBanquetPackage(body: UpsertBanquetPackageRequest) {
  const { data } = await apiClient.post<BanquetPackageDto>('/hotel/banquet/packages', body);
  return data;
}
export async function updateBanquetPackage(id: string, body: UpsertBanquetPackageRequest) {
  const { data } = await apiClient.put<BanquetPackageDto>(`/hotel/banquet/packages/${id}`, body);
  return data;
}
export async function setBanquetPackageActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<BanquetPackageDto>(`/hotel/banquet/packages/${id}/active`, { isActive });
  return data;
}
export async function listBanquetBookings(params?: { from?: string; to?: string; status?: string }) {
  const { data } = await apiClient.get<BanquetBookingDto[]>('/hotel/banquet/bookings', { params });
  return data;
}
export async function createBanquetBooking(body: UpsertBanquetBookingRequest) {
  const { data } = await apiClient.post<BanquetBookingDto>('/hotel/banquet/bookings', body);
  return data;
}
export async function updateBanquetBooking(id: string, body: UpsertBanquetBookingRequest) {
  const { data } = await apiClient.put<BanquetBookingDto>(`/hotel/banquet/bookings/${id}`, body);
  return data;
}
export async function setBanquetBookingStatus(id: string, status: string) {
  const { data } = await apiClient.patch<BanquetBookingDto>(`/hotel/banquet/bookings/${id}/status`, { status });
  return data;
}

// ---- Notifications (the hotel bell) ---------------------------------------
export interface HotelNotificationAlert {
  kind: string;
  title: string;
  body: string;
  link: string | null;
}
export interface HotelNotificationEvent {
  id: string;
  kind: string;
  title: string;
  body: string | null;
  relatedId: string | null;
  isRead: boolean;
  createdAtUtc: string;
}
export interface HotelNotificationFeed {
  alerts: HotelNotificationAlert[];
  events: HotelNotificationEvent[];
}
export async function getHotelNotifications() {
  const { data } = await apiClient.get<HotelNotificationFeed>('/hotel/notifications');
  return data;
}
export async function markHotelNotificationsRead() {
  const { data } = await apiClient.post<number>('/hotel/notifications/read-all');
  return data;
}

// ---- Master folio (shared group bill) -------------------------------------
export interface MasterFolioDto {
  id: string;
  name: string;
  customerName: string | null;
  phone: string | null;
  notes: string | null;
  memberCount: number;
  openCount: number;
  totalCharges: number;
  totalPaid: number;
  totalBalance: number;
  allSettled: boolean;
  createdAtUtc: string;
}
export interface MasterFolioMemberDto {
  folioId: string;
  roomStayId: string;
  roomNumber: string;
  guestName: string;
  status: string;
  totalCharges: number;
  totalPaid: number;
  balance: number;
  minibarCheckRequired: boolean;
}
export interface MasterFolioDetailDto {
  master: MasterFolioDto;
  members: MasterFolioMemberDto[];
}
export async function listMasterFolios() {
  const { data } = await apiClient.get<MasterFolioDto[]>('/hotel/folios/masters');
  return data;
}
export async function getMasterFolio(id: string) {
  const { data } = await apiClient.get<MasterFolioDetailDto>(`/hotel/folios/masters/${id}`);
  return data;
}
export async function createMasterFolio(body: { name: string; customerName?: string | null; phone?: string | null; notes?: string | null; folioIds: string[] }) {
  const { data } = await apiClient.post<MasterFolioDetailDto>('/hotel/folios/masters', body);
  return data;
}
export async function updateMasterFolio(id: string, body: { name: string; customerName?: string | null; phone?: string | null; notes?: string | null }) {
  const { data } = await apiClient.put<MasterFolioDetailDto>(`/hotel/folios/masters/${id}`, body);
  return data;
}
export async function linkFolioToMaster(masterId: string, folioId: string) {
  const { data } = await apiClient.post<MasterFolioDetailDto>(`/hotel/folios/masters/${masterId}/folios`, { folioId });
  return data;
}
export async function unlinkFolioFromMaster(masterId: string, folioId: string) {
  const { data } = await apiClient.delete<MasterFolioDetailDto>(`/hotel/folios/masters/${masterId}/folios/${folioId}`);
  return data;
}
export async function settleMasterFolio(masterId: string, body: { paymentMode: string; amount: number; reference?: string | null; minibarChecked?: boolean; companyPartyId?: string | null }) {
  const { data } = await apiClient.post<MasterFolioDetailDto>(`/hotel/folios/masters/${masterId}/settle`, body);
  return data;
}

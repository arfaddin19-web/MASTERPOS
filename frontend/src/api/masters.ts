import { apiClient } from './client';
import type {
  DiningTableDto,
  LoyaltySettingsDto,
  PartyDto,
  PartyType,
  ProductCategoryDto,
  ProductDto,
  ProductGroupDto,
  ProductType,
  UnitDto,
  WarehouseDto,
} from './types';

export async function listProducts(params?: { search?: string; categoryId?: string; productType?: string }) {
  const { data } = await apiClient.get<ProductDto[]>('/masters/products', { params });
  return data;
}

export interface UpsertProductUnitConversion {
  unitId: string;
  factor: number;
}

export interface UpsertProductRequest {
  name: string;
  itemCode?: string | null;
  productType: ProductType;
  categoryId?: string | null;
  groupId?: string | null;
  unitId: string;
  defaultWarehouseId?: string | null;
  barcode?: string | null;
  purchasePrice: number;
  salePrice: number;
  isVatApplicable: boolean;
  reorderLevel: number;
  kotStation?: 'Kitchen' | 'Bar' | null;
  prepTimeMinutes?: number | null;
  trackInPos: boolean;
  isActive: boolean;
  isRecipe?: boolean;
  unitConversions?: UpsertProductUnitConversion[];
  /** Publish to the website menu (default false — an item reaches the public
   *  site only when somebody ticks it). */
  isOnlineVisible?: boolean;
  onlineDescription?: string | null;
}

export async function createProduct(request: UpsertProductRequest) {
  const { data } = await apiClient.post<ProductDto>('/masters/products', request);
  return data;
}

export async function getProduct(id: string) {
  const { data } = await apiClient.get<ProductDto>(`/masters/products/${id}`);
  return data;
}

/** Replaces the POS card order in one call: `productIds` in the sequence the
 *  cards should appear. The server numbers them 1..N; items not listed keep
 *  their serial (null = end of the list, then by name). Presentation only, so
 *  it is allowed on items that already have transaction history. */
export async function setProductOrder(productIds: string[]) {
  await apiClient.put('/masters/products/order', { productIds });
}

export async function updateProduct(id: string, request: UpsertProductRequest) {
  const { data } = await apiClient.put<ProductDto>(`/masters/products/${id}`, request);
  return data;
}

export async function setProductActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<ProductDto>(`/masters/products/${id}/active`, { isActive });
  return data;
}

export async function deleteProduct(id: string) {
  await apiClient.delete(`/masters/products/${id}`);
}

export async function uploadProductImage(id: string, file: File) {
  const form = new FormData();
  form.append('file', file);
  const { data } = await apiClient.put<ProductDto>(`/masters/products/${id}/image`, form);
  return data;
}

export async function deleteProductImage(id: string) {
  const { data } = await apiClient.delete<ProductDto>(`/masters/products/${id}/image`);
  return data;
}

// Fetches the picture as a blob so the Authorization header flows (a plain
// <img src="/api/..."> can't carry the bearer token). The service worker never
// caches /api/* (network-only), so a replaced picture always shows up fresh.
export async function fetchProductImage(id: string) {
  const { data } = await apiClient.get<Blob>(`/masters/products/${id}/image`, { responseType: 'blob' });
  return data;
}

export interface ProductBomLineDto {
  componentProductId: string;
  componentProductName: string;
  unitName: string;
  quantity: number;
}

export async function getProductBom(id: string) {
  const { data } = await apiClient.get<ProductBomLineDto[]>(`/masters/products/${id}/bom`);
  return data;
}

export async function setProductBom(id: string, lines: { componentProductId: string; quantity: number }[]) {
  const { data } = await apiClient.put<ProductBomLineDto[]>(`/masters/products/${id}/bom`, { lines });
  return data;
}

export async function listCategories() {
  const { data } = await apiClient.get<ProductCategoryDto[]>('/masters/categories');
  return data;
}

export async function createCategory(name: string, parentCategoryId?: string | null) {
  const { data } = await apiClient.post<ProductCategoryDto>('/masters/categories', { name, parentCategoryId });
  return data;
}

export async function updateCategory(id: string, name: string, parentCategoryId?: string | null) {
  const { data } = await apiClient.put<ProductCategoryDto>(`/masters/categories/${id}`, { name, parentCategoryId });
  return data;
}

export async function deleteCategory(id: string) {
  await apiClient.delete(`/masters/categories/${id}`);
}

export async function listGroups() {
  const { data } = await apiClient.get<ProductGroupDto[]>('/masters/groups');
  return data;
}

export async function createGroup(name: string) {
  const { data } = await apiClient.post<ProductGroupDto>('/masters/groups', { name });
  return data;
}

export async function updateGroup(id: string, name: string) {
  const { data } = await apiClient.put<ProductGroupDto>(`/masters/groups/${id}`, { name });
  return data;
}

export async function deleteGroup(id: string) {
  await apiClient.delete(`/masters/groups/${id}`);
}

export async function listUnits() {
  const { data } = await apiClient.get<UnitDto[]>('/masters/units');
  return data;
}

export async function createUnit(name: string, shortCode?: string | null) {
  const { data } = await apiClient.post<UnitDto>('/masters/units', { name, shortCode });
  return data;
}

export async function updateUnit(id: string, name: string, shortCode?: string | null) {
  const { data } = await apiClient.put<UnitDto>(`/masters/units/${id}`, { name, shortCode });
  return data;
}

export async function deleteUnit(id: string) {
  await apiClient.delete(`/masters/units/${id}`);
}

export async function listWarehouses() {
  const { data } = await apiClient.get<WarehouseDto[]>('/masters/warehouses');
  return data;
}

export async function createWarehouse(name: string, branchId: string, isDefault: boolean) {
  const { data } = await apiClient.post<WarehouseDto>('/masters/warehouses', { name, branchId, isDefault });
  return data;
}

export async function updateWarehouse(id: string, name: string, isDefault: boolean) {
  const { data } = await apiClient.put<WarehouseDto>(`/masters/warehouses/${id}`, { name, isDefault });
  return data;
}

export async function deleteWarehouse(id: string) {
  await apiClient.delete(`/masters/warehouses/${id}`);
}

export async function listTables(branchId?: string) {
  const { data } = await apiClient.get<DiningTableDto[]>('/masters/tables', { params: { branchId } });
  return data;
}

export async function createTable(request: { branchId: string; tableNumber: string; floorLabel?: string | null; seats: number }) {
  const { data } = await apiClient.post<DiningTableDto>('/masters/tables', request);
  return data;
}

export async function updateTable(id: string, request: { tableNumber: string; floorLabel?: string | null; seats: number }) {
  const { data } = await apiClient.put<DiningTableDto>(`/masters/tables/${id}`, request);
  return data;
}

export async function deleteTable(id: string) {
  await apiClient.delete(`/masters/tables/${id}`);
}

export interface UpsertPartyRequest {
  partyType: PartyType;
  name: string;
  phone?: string | null;
  email?: string | null;
  address?: string | null;
  vatOrPanNumber?: string | null;
  openingBalanceAmount: number;
  openingBalanceType: 'Dr' | 'Cr';
  creditLimit?: number | null;
  isMember?: boolean;
  grade?: string | null;
}

export async function listParties(params?: { partyType?: string; activeOnly?: boolean; memberOnly?: boolean }) {
  const { data } = await apiClient.get<PartyDto[]>('/masters/parties', { params });
  return data;
}

export async function createParty(request: UpsertPartyRequest) {
  const { data } = await apiClient.post<PartyDto>('/masters/parties', request);
  return data;
}

export async function updateParty(id: string, request: UpsertPartyRequest) {
  const { data } = await apiClient.put<PartyDto>(`/masters/parties/${id}`, request);
  return data;
}

export async function setPartyMember(id: string, isMember: boolean, grade?: string | null) {
  const { data } = await apiClient.patch<PartyDto>(`/masters/parties/${id}/member`, { isMember, grade });
  return data;
}

export async function setPartyActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<PartyDto>(`/masters/parties/${id}/active`, { isActive });
  return data;
}

export async function deleteParty(id: string) {
  await apiClient.delete(`/masters/parties/${id}`);
}

export interface UpdateLoyaltySettingsRequest {
  silverEarnRate: number;
  goldEarnRate: number;
  platinumEarnRate: number;
  silverRedeemRsPerPoint: number;
  goldRedeemRsPerPoint: number;
  platinumRedeemRsPerPoint: number;
}

export async function getLoyaltySettings() {
  const { data } = await apiClient.get<LoyaltySettingsDto>('/masters/loyalty-settings');
  return data;
}

export async function updateLoyaltySettings(request: UpdateLoyaltySettingsRequest) {
  const { data } = await apiClient.put<LoyaltySettingsDto>('/masters/loyalty-settings', request);
  return data;
}

export async function redeemPartyPoints(id: string, points: number) {
  const { data } = await apiClient.post<PartyDto>(`/masters/parties/${id}/redeem-points`, { points });
  return data;
}

import { AppShell } from '../components/AppShell';
import { ProductsTab } from './masters/ProductsTab';
import { BomTab } from './masters/BomTab';
import { LookupTab } from './masters/LookupTab';
import { PartiesTab } from './masters/PartiesTab';
import { MembersTab } from './masters/MembersTab';
import { TablesTab } from './masters/TablesTab';
import { DiscountOffersTab } from './masters/DiscountOffersTab';

export function MastersProductsPage() {
  return (
    <AppShell bare title="Products">
      <div className="products-bare"><ProductsTab /></div>
    </AppShell>
  );
}
export function MastersUnitsPage() {
  return <AppShell title="Units" subtitle="Units of measure"><LookupTab kind="Unit" /></AppShell>;
}
export function MastersCategoriesPage() {
  return <AppShell title="Categories" subtitle="Product categories"><LookupTab kind="Category" /></AppShell>;
}
export function MastersGroupsPage() {
  return <AppShell title="Groups" subtitle="Product groups"><LookupTab kind="Group" /></AppShell>;
}
export function MastersBomPage() {
  return <AppShell bare title="BOM / Recipe"><div className="products-bare"><BomTab /></div></AppShell>;
}
export function MastersPartiesPage() {
  return <AppShell noTopbar><PartiesTab /></AppShell>;
}
export function MastersMembersPage() {
  return <AppShell noTopbar><MembersTab /></AppShell>;
}
export function MastersTablesPage() {
  return <AppShell noTopbar><TablesTab /></AppShell>;
}
export function MastersWarehousesPage() {
  return <AppShell title="Warehouses" subtitle="Storage locations"><LookupTab kind="Warehouse" /></AppShell>;
}
export function MastersDiscountOffersPage() {
  return <AppShell noTopbar><DiscountOffersTab /></AppShell>;
}

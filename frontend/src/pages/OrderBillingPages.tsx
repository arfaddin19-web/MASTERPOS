import { AppShell } from '../components/AppShell';
import { FloorGrid } from './floor/FloorGrid';
import { useNavigate } from 'react-router-dom';

// ORDER: the floor's "add items" console. Shows every table + status; picking
// one drops you into ordering for that table (product grid + cart). The POS
// page already carries this exact flow and deep-links to a table, so we
// launch it with the chosen table selected. Takeaway opens the POS directly
// without picking a table.
export function OrderPage() {
  const navigate = useNavigate();
  return (
    <AppShell
      title="Order"
      subtitle="Open a table to add & manage items"
      topbarExtra={
        <button className="btn btn-primary" onClick={() => navigate('/pos', { state: { orderType: 'Takeaway' } })}>
          Takeaway
        </button>
      }
    >
      <FloorGrid onPick={(tableId) => navigate('/pos', { state: { tableId } })} />
    </AppShell>
  );
}

// BILLING: the floor's "take payment" console. Picking a table opens that
// table's order for billing (tender, discounts, payment modes).
export function BillingPage() {
  const navigate = useNavigate();
  return (
    <AppShell title="Billing" subtitle="Take payment for an open table">
      <FloorGrid onPick={(tableId) => navigate('/pos', { state: { tableId, mode: 'billing' } })} />
    </AppShell>
  );
}

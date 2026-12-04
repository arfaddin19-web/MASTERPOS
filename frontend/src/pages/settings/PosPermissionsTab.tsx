import { Banner, Switch } from '../../components/Shared';
import { RoleChips } from './RoleChips';
import type { RolesAdmin } from './useRolesAdmin';

export function PosPermissionsTab({ admin }: { admin: RolesAdmin }) {
  const { billing, setBillingField, saveRoleMutation, selectedRoleId, rolesQuery } = admin;

  function num(value: number | null) {
    return value === null ? '' : String(value);
  }

  const noRole = !selectedRoleId || (rolesQuery.data?.length ?? 0) === 0;

  return (
    <>
      <Banner banner={admin.banner} onClear={admin.clear} />

      <RoleChips admin={admin} />

      <div className="card" style={{ padding: 16 }}>
        <div className="card-head" style={{ marginBottom: 10 }}>
          <div>
            <div className="card-title" style={{ fontSize: 15, fontWeight: 600 }}>POS Permissions</div>
            <div className="page-sub">
              Limits and allowances for staff taking orders or settling bills at the register.
            </div>
          </div>
          <button
            className="btn btn-primary"
            disabled={noRole || saveRoleMutation.isPending}
            onClick={() => saveRoleMutation.mutate()}
          >
            {saveRoleMutation.isPending ? <span className="spinner" /> : 'Save Billing'}
          </button>
        </div>

        {noRole && <div className="page-sub" style={{ marginBottom: 12 }}>Select a role above to edit its billing policy.</div>}

        <div className="field-grid" style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: 14 }}>
          <div className="field">
            <label>Max discount (%)</label>
            <input
              className="input"
              type="number"
              min={0}
              max={100}
              placeholder="Unlimited"
              value={num(billing.maxDiscountPct)}
              onChange={(e) => setBillingField('maxDiscountPct', e.target.value === '' ? null : Math.min(100, Math.max(0, Number(e.target.value))))}
            />
          </div>
          <div className="field">
            <label>Max discount (amount)</label>
            <input
              className="input"
              type="number"
              min={0}
              placeholder="Unlimited"
              value={num(billing.maxDiscountAmount)}
              onChange={(e) => setBillingField('maxDiscountAmount', e.target.value === '' ? null : Math.max(0, Number(e.target.value)))}
            />
          </div>
          <div className="field">
            <label>Allow credit sales</label>
            <Switch on={billing.allowCredit} onToggle={() => setBillingField('allowCredit', !billing.allowCredit)} />
          </div>
          <div className="field">
            <label>Credit limit (amount/order)</label>
            <input
              className="input"
              type="number"
              min={0}
              placeholder="Unlimited"
              disabled={!billing.allowCredit}
              value={num(billing.creditLimit)}
              onChange={(e) => setBillingField('creditLimit', e.target.value === '' ? null : Math.max(0, Number(e.target.value)))}
            />
          </div>
          <div className="field">
            <label>Allow bill cancel / refund / void</label>
            <Switch on={billing.allowCancelSale} onToggle={() => setBillingField('allowCancelSale', !billing.allowCancelSale)} />
          </div>
          <div className="field">
            <label>Allow staff credit (employee dining)</label>
            <Switch on={billing.allowStaffCredit} onToggle={() => setBillingField('allowStaffCredit', !billing.allowStaffCredit)} />
          </div>
          <div className="field">
            <label>Allow free items / give-away</label>
            <Switch on={billing.allowFreeItem} onToggle={() => setBillingField('allowFreeItem', !billing.allowFreeItem)} />
          </div>
        </div>
      </div>
    </>
  );
}
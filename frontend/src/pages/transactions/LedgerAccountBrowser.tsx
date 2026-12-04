import { Fragment, forwardRef, useEffect, useImperativeHandle, useState, type ReactNode } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { createAccount, deleteAccount, updateAccount } from '../../api/accounting';
import type { AccountType, ChartOfAccountDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';

const TYPES: AccountType[] = ['Asset', 'Liability', 'Equity', 'Income', 'Expense'];

interface Node {
  a: ChartOfAccountDto;
  children: Node[];
}

function buildTree(rows: ChartOfAccountDto[]): Node[] {
  const nodes = new Map<string, Node>();
  for (const a of rows) nodes.set(a.id, { a, children: [] });
  const roots: Node[] = [];
  for (const n of nodes.values()) {
    const pid = n.a.parentAccountId;
    if (pid && nodes.has(pid)) nodes.get(pid)!.children.push(n);
    else roots.push(n);
  }
  const sort = (list: Node[]) => {
    list.sort((x, y) => x.a.name.localeCompare(y.a.name));
    for (const n of list) sort(n.children);
  };
  sort(roots);
  return roots;
}

function TreeRows({
  node,
  depth,
  selectedId,
  expanded,
  onSelect,
  onToggle,
}: {
  node: Node;
  depth: number;
  selectedId: string | null;
  expanded: Set<string>;
  onSelect: (id: string) => void;
  onToggle: (id: string) => void;
}) {
  const a = node.a;
  const hasChildren = node.children.length > 0;
  const open = expanded.has(a.id);
  return (
    <Fragment>
      <tr
        className={`row-clickable${a.id === selectedId ? ' row-selected' : ''}`}
        onClick={() => {
          onSelect(a.id);
          if (hasChildren) onToggle(a.id);
        }}
      >
        <td style={{ color: 'var(--text)', fontWeight: hasChildren ? 600 : 400, paddingLeft: 8 + depth * 16 }}>
          {hasChildren ? (
            <button className="acc-caret" title={open ? 'Collapse' : 'Expand'} onClick={(e) => { e.stopPropagation(); onToggle(a.id); }}>
              {open ? '▾' : '▸'}
            </button>
          ) : (
            <span className="acc-caret acc-caret-noop">{depth > 0 ? '·' : ''}</span>
          )}
          {a.name}
          {a.isGroup && <span className="badge badge-neutral" style={{ marginLeft: 6 }}>Group</span>}
          {a.isSystemAccount && <span className="badge badge-gold" style={{ marginLeft: 6 }}>System</span>}
        </td>
        <td>{a.parentAccountName ?? '—'}</td>
        <td>{a.accountType}</td>
      </tr>
      {open &&
        node.children.map((c) => (
          <TreeRows key={c.a.id} node={c} depth={depth + 1} selectedId={selectedId} expanded={expanded} onSelect={onSelect} onToggle={onToggle} />
        ))}
    </Fragment>
  );
}

/** One row of the flat (filtered) list. Same columns as the tree view so
 *  switching between them doesn't move anything horizontally. */
function AccountRow({ a, selectedId, onSelect }: { a: ChartOfAccountDto; selectedId: string | null; onSelect: (id: string) => void }) {
  return (
    <tr className={`row-clickable${a.id === selectedId ? ' row-selected' : ''}`} onClick={() => onSelect(a.id)}>
      <td style={{ color: 'var(--text)', fontWeight: a.isGroup ? 600 : 400, paddingLeft: 8 }}>
        {a.name}
        {a.isGroup && <span className="badge badge-neutral" style={{ marginLeft: 6 }}>Group</span>}
        {a.isSystemAccount && <span className="badge badge-gold" style={{ marginLeft: 6 }}>System</span>}
      </td>
      <td>{a.parentAccountName ?? '—'}</td>
      <td>{a.accountType}</td>
    </tr>
  );
}

type Mode = 'new' | 'view' | 'edit';
export type CreateMode = 'group' | 'ledger' | 'subLedger';

/** Which slice of the chart the list is showing. 'all' draws the full tree;
 *  the rest flatten to just that tier (the 'Under' column still shows where
 *  each one sits, so nothing is lost). */
export type ViewFilter = 'all' | 'groups' | 'ledgers' | 'subLedgers';

/** The view-filter buttons, exported so a page header can render them (see
 *  `hideFilter`) without this file owning their layout. */
export const CHART_OF_ACCOUNTS_VIEWS: { key: ViewFilter; label: string; plural: string }[] = [
  { key: 'all', label: 'All', plural: 'Accounts' },
  { key: 'groups', label: 'Groups only', plural: 'Groups' },
  { key: 'ledgers', label: 'Ledgers only', plural: 'Ledgers' },
  { key: 'subLedgers', label: 'Sub-ledgers only', plural: 'Sub-ledgers' },
];

/** The filter keys are plural, the tier names singular — bridge the two. */
const TIER_FOR_VIEW: Partial<Record<ViewFilter, CreateMode>> = {
  groups: 'group',
  ledgers: 'ledger',
  subLedgers: 'subLedger',
};
const VIEW_FOR_TIER: Record<CreateMode, ViewFilter> = {
  group: 'groups',
  ledger: 'ledgers',
  subLedger: 'subLedgers',
};

/** A row's tier: a group, a ledger hanging off a group (or top level), or a
 *  sub-ledger hanging off a ledger. The single definition used by the view
 *  filter, the parent pickers, the row labels and the header counts. */
export function tierOfAccount(all: ChartOfAccountDto[], a: ChartOfAccountDto): CreateMode {
  if (a.isGroup) return 'group';
  const parent = a.parentAccountId ? all.find((x) => x.id === a.parentAccountId) : undefined;
  return a.parentAccountId != null && parent && !parent.isGroup ? 'subLedger' : 'ledger';
}

/** How many accounts sit in each view, so a header can label its filter. */
export function tierCounts(all: ChartOfAccountDto[]): Record<ViewFilter, number> {
  const counts: Record<ViewFilter, number> = { all: all.length, groups: 0, ledgers: 0, subLedgers: 0 };
  for (const a of all) counts[VIEW_FOR_TIER[tierOfAccount(all, a)]] += 1;
  return counts;
}

export const MODE_DEF: Record<
  CreateMode,
  { noun: string; isGroup: boolean; parentLabel: string; allowTopLevel?: boolean; requiresParent: boolean }
> = {
  group: { noun: 'Group', isGroup: true, parentLabel: 'Under Group', allowTopLevel: true, requiresParent: false },
  ledger: { noun: 'Ledger', isGroup: false, parentLabel: 'Parent (Ledger Group)', requiresParent: true },
  subLedger: { noun: 'Sub-ledger', isGroup: false, parentLabel: 'Under (Ledger Account)', requiresParent: true },
};

export interface LedgerAccountBrowserNewState {
  createMode: CreateMode;
  open: boolean;
}

export interface LedgerAccountBrowserHandle {
  openNew: (m: CreateMode) => void;
  lockNew: () => void;
}

interface LedgerAccountBrowserProps {
  rows: ChartOfAccountDto[];
  all: ChartOfAccountDto[];
  createModes: CreateMode[];
  plural?: string;
  emptyText?: string;
  helpText?: string;
  defaultExpanded?: boolean;
  /** When true the in-content toolbar (count chip + '+ New' buttons) is not
   *  rendered — the page header provides them instead. */
  hideToolbar?: boolean;
  /** When true the in-content view-filter row is not rendered, so a page
   *  header can show `CHART_OF_ACCOUNTS_VIEWS` beside the page title instead.
   *  Pair it with `viewFilter` + `onViewFilterChange` so the header's buttons
   *  still drive the list. */
  hideFilter?: boolean;
  viewFilter?: ViewFilter;
  onViewFilterChange?: (v: ViewFilter) => void;
  /** Reports create-form open state so a page header can mirror the
   *  '+ New' / '✕ Close' toggle. */
  onNewStateChange?: (s: LedgerAccountBrowserNewState) => void;
}

/** Shared three-tier ledger browser: an expandable tree of groups / ledgers /
 *  sub-ledgers with an edit panel on the right showing the selected node.
 *  Clicking a row opens View mode (with Edit + Deactivate); clicking a parent
 *  row also toggles its children. One '+ New …' button per requested tier
 *  reopens the create form scoped to that tier. Create/edit both run through
 *  the same upsert API so the backend's three-tier rules apply identically. */
export const LedgerAccountBrowser = forwardRef<LedgerAccountBrowserHandle, LedgerAccountBrowserProps>(function LedgerAccountBrowser(
  {
    rows,
    all,
    createModes,
    plural = 'Accounts',
    emptyText,
    helpText,
    defaultExpanded,
    hideToolbar,
    hideFilter,
    viewFilter: viewFilterProp,
    onViewFilterChange,
    onNewStateChange,
  }: LedgerAccountBrowserProps,
  ref,
) {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [mode, setMode] = useState<Mode>('new');
  const [newOpen, setNewOpen] = useState(false); // create form unlocked
  const [createMode, setCreateMode] = useState<CreateMode>('group');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [parentAccountId, setParentAccountId] = useState('');
  const [formType, setFormType] = useState<AccountType>('Asset');
  const [expanded, setExpanded] = useState<Set<string>>(() => {
    const s = new Set<string>();
    if (defaultExpanded) {
      const ids = new Set(rows.map((r) => r.id));
      for (const a of rows) if (a.parentAccountId && ids.has(a.parentAccountId)) s.add(a.parentAccountId);
    }
    return s;
  });
  // Uncontrolled by default; a header that renders the filter owns the value.
  const [internalViewFilter, setInternalViewFilter] = useState<ViewFilter>('all');
  const viewFilter = viewFilterProp ?? internalViewFilter;
  const setViewFilter = onViewFilterChange ?? setInternalViewFilter;

  const selected = selectedId ? (all.find((a) => a.id === selectedId) ?? null) : null;
  const isParentGroup = (id: string) => all.find((a) => a.id === id)?.isGroup === true;
  const tierOf = (a: ChartOfAccountDto): CreateMode => tierOfAccount(all, a);
  const tierNoun = (a: ChartOfAccountDto) => MODE_DEF[tierOf(a)].noun;

  const groups = all.filter((a) => a.isGroup).sort((a, b) => a.name.localeCompare(b.name));
  const ledgers = all
    .filter((a) => !a.isGroup && (a.parentAccountId == null || isParentGroup(a.parentAccountId)))
    .sort((a, b) => a.name.localeCompare(b.name));

  /** Parents a new account of `modeFor` may sit under: groups for a group or a
   *  ledger, ledgers for a sub-ledger — and only those matching `type`, since
   *  the type is chosen first and a child always shares its parent's type. */
  function parentOptionsFor(modeFor: CreateMode, excludeId: string | null, type: AccountType): ChartOfAccountDto[] {
    const base = (modeFor === 'subLedger' ? ledgers : groups).filter((p) => p.accountType === type);
    return excludeId ? base.filter((p) => p.id !== excludeId) : base;
  }

  /** The tier the open form is creating/editing — the selected account's own
   *  tier in edit mode, otherwise whichever "+ New" button was pressed. */
  const formMode: CreateMode = mode === 'edit' && selected ? tierOf(selected) : createMode;

  /** Account type is picked first, so changing it must drop a parent that no
   *  longer matches — otherwise the select would hold a value that isn't in
   *  its own option list. */
  function onTypeChange(t: AccountType) {
    setFormType(t);
    const allowed = parentOptionsFor(formMode, mode === 'edit' ? (selected?.id ?? null) : null, t);
    setParentAccountId((cur) => (cur && allowed.some((p) => p.id === cur) ? cur : ''));
  }

  const def = MODE_DEF[formMode];
  const locked = mode === 'new' && !newOpen;
  const isNewOpen = mode === 'new' && newOpen;

  function openNew(m: CreateMode) {
    setCreateMode(m);
    setName('');
    setParentAccountId(MODE_DEF[m].allowTopLevel ? '' : '');
    setFormType('Asset');
    setSelectedId(null);
    setMode('new');
    setNewOpen(true);
  }

  function lockNew() {
    setSelectedId(null);
    setMode('new');
    setNewOpen(false);
  }

  function openView(id: string) {
    setSelectedId(id);
    setMode('view');
  }

  useImperativeHandle(ref, () => ({
    openNew: (m) => openNew(m),
    lockNew,
  }));

  useEffect(() => {
    onNewStateChange?.({ createMode, open: mode === 'new' && newOpen });
  }, [mode, newOpen, createMode, onNewStateChange]);

  function openEdit() {
    if (!selected) return;
    setName(selected.name);
    setParentAccountId(selected.parentAccountId ?? '');
    setFormType(selected.accountType as AccountType);
    setMode('edit');
  }

  function toggle(id: string) {
    setExpanded((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  const createMutation = useMutation({
    mutationFn: () => {
      const trimmed = name.trim();
      if (!trimmed) throw new Error(`${def.noun} name is required.`);
      if (def.requiresParent && !parentAccountId) throw new Error(`Select a parent for the new ${def.noun.toLowerCase()}.`);
      return createAccount({ name: trimmed, accountType: formType, parentAccountId: parentAccountId || null, isGroup: def.isGroup });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed(`${def.noun} created.`);
      lockNew();
    },
    onError: fail,
  });

  const updateMutation = useMutation({
    mutationFn: () => {
      if (!selected) throw new Error('Nothing selected.');
      const trimmed = name.trim();
      if (!trimmed) throw new Error(`${tierNoun(selected)} name is required.`);
      if (!selected.isGroup && !parentAccountId) throw new Error(`Select a parent for the new ${tierNoun(selected).toLowerCase()}.`);
      return updateAccount(selected.id, {
        name: trimmed,
        accountType: formType,
        parentAccountId: parentAccountId || null,
        isGroup: selected.isGroup,
      });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed(`${selected?.name} updated.`);
      setMode('view');
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => {
      if (!selected) throw new Error('Nothing selected.');
      return deleteAccount(selected.id);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed(`'${selected?.name}' deactivated.`);
      lockNew();
    },
    onError: fail,
  });

  const tree = buildTree(rows);

  const parentOptions = parentOptionsFor(formMode, mode === 'edit' ? (selected?.id ?? null) : null, formType);

  // 'all' shows the tree; the tier filters flatten to just that slice.
  const viewLabel = CHART_OF_ACCOUNTS_VIEWS.find((v) => v.key === viewFilter)?.plural ?? 'Accounts';
  const viewTier = TIER_FOR_VIEW[viewFilter];
  const flatRows = (viewTier ? rows.filter((a) => tierOf(a) === viewTier) : []).sort((a, b) => a.name.localeCompare(b.name));

  const form = (): ReactNode => {
    if (mode === 'view' && selected)
      return (
        <div className="form-card compact" style={{ minHeight: 0, overflow: 'auto' }}>
          <div className="form-head">
            <div className="form-card-title">
              {selected.name}
              {selected.isSystemAccount && <span className="badge badge-gold" style={{ marginLeft: 6 }}>System</span>}
            </div>
            <div className="form-head-actions">
              <button className="btn" style={{ padding: '6px 12px', fontSize: 12.5 }} disabled={selected.isSystemAccount} onClick={openEdit}>
                Edit
              </button>
              <button className="close-x" onClick={lockNew}>
                ✕
              </button>
            </div>
          </div>
          <div className="page-sub">
            {tierNoun(selected)} · {selected.accountType}
          </div>
          <div className="view-grid" style={{ marginTop: 0 }}>
            <div>
              <span className="view-label">Name</span>
              <span>{selected.name}</span>
            </div>
            <div>
              <span className="view-label">Type</span>
              <span>{selected.accountType}</span>
            </div>
            <div>
              <span className="view-label">Under</span>
              <span>{selected.parentAccountName ?? '— (top level)'}</span>
            </div>
            <div>
              <span className="view-label">Tier</span>
              <span>{tierNoun(selected)}</span>
            </div>
          </div>
          {selected.isSystemAccount && (
            <div className="muted" style={{ fontSize: 11 }}>
              System accounts are seeded automatically and can't be edited or deactivated.
            </div>
          )}
          <div className="jv-actions">
            <button className="btn btn-danger" style={{ justifyContent: 'center', padding: '10px' }} disabled={selected.isSystemAccount || deleteMutation.isPending} onClick={() => onDeactivate(selected)}>
              {deleteMutation.isPending ? <span className="spinner" /> : 'Deactivate'}
            </button>
          </div>
        </div>
      );

    return (
      <div className="form-card compact" style={{ minHeight: 0, overflow: 'auto' }}>
        <div className="form-head">
          <div className="form-card-title">
            {mode === 'edit' && selected ? `Edit ${tierNoun(selected)}` : `New ${def.noun}`}
            {locked && (
              <span className="muted" style={{ fontSize: 11, marginLeft: 8 }}>
                locked
              </span>
            )}
          </div>
          {mode === 'edit' ? (
            <button className="close-x" onClick={() => setMode('view')}>
              ✕
            </button>
          ) : (
            <button className="close-x" onClick={lockNew}>
              ✕
            </button>
          )}
        </div>
        <div className="field">
          <label>Account Type</label>
          <select className="input" value={formType} disabled={locked} onChange={(e) => onTypeChange(e.target.value as AccountType)}>
            {TYPES.map((t) => (
              <option key={t} value={t}>
                {t}
              </option>
            ))}
          </select>
        </div>
        <div className="field">
          <label>{mode === 'edit' ? 'Under' : def.parentLabel}</label>
          <select className="input" value={parentAccountId} disabled={locked} onChange={(e) => setParentAccountId(e.target.value)}>
            {(mode === 'edit' ? selected?.isGroup === true : Boolean(def.allowTopLevel)) ? (
              <option value="">— Top Level —</option>
            ) : (
              <option value="">— Select —</option>
            )}
            {parentOptions.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
          <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>
            {parentOptions.length === 0
              ? `No ${formMode === 'subLedger' ? 'ledger' : 'group'} of type ${formType} yet — create one first.`
              : `Showing ${formMode === 'subLedger' ? 'ledgers' : 'ledger groups'} of type ${formType} only.`}
          </div>
        </div>
        <div className="field">
          <label>Name</label>
          <input className="input" value={name} disabled={locked} onChange={(e) => setName(e.target.value)} placeholder={`e.g. ${MODE_DEF[formMode].noun} name`} />
        </div>
        {def.requiresParent && !parentAccountId && mode === 'new' && (
          <div className="muted" style={{ fontSize: 11 }}>
            A {def.noun.toLowerCase()} must sit under its parent ({def.parentLabel.toLowerCase()}).
          </div>
        )}
        {locked && (
          <div className="muted" style={{ fontSize: 11 }}>
            Locked — click a '+ New …' button to enable entry, or click an account on the left to view it.
          </div>
        )}
        <div className="jv-actions">
          {mode === 'edit' ? (
            <>
              <button className="btn" style={{ justifyContent: 'center', padding: '10px' }} onClick={() => setMode('view')}>
                Cancel
              </button>
              <button className="btn btn-primary" style={{ justifyContent: 'center', padding: '10px' }} disabled={locked || updateMutation.isPending} onClick={() => updateMutation.mutate()}>
                {updateMutation.isPending ? <span className="spinner" /> : 'Save Changes'}
              </button>
            </>
          ) : (
            <button className="btn btn-primary btn-block" disabled={locked || createMutation.isPending} onClick={() => createMutation.mutate()}>
              {createMutation.isPending ? <span className="spinner" /> : `Create ${def.noun}`}
            </button>
          )}
        </div>
      </div>
    );
  };

  function onDeactivate(account: ChartOfAccountDto) {
    const ok = window.confirm(
      `Deactivate '${account.name}'?\n\nIt will be hidden from all lists and reports. This is blocked while the account has journal entries, opening balances, or child accounts.\n\nContinue?`,
    );
    if (ok) deleteMutation.mutate();
  }

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div style={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0, gap: 12 }}>
        {!hideToolbar && (
          <div className="toolbar" style={{ marginBottom: 0 }}>
            <div className="chip">
              {rows.length} {plural}
            </div>
            <div style={{ display: 'flex', gap: 8 }}>
              {createModes.map((m) => (
                <button
                  key={m}
                  className={`btn${MODE_DEF[m].isGroup ? ' btn-primary' : ''}`}
                  onClick={() => {
                    if (isNewOpen && createMode === m) lockNew();
                    else openNew(m);
                  }}
                >
                  {isNewOpen && createMode === m ? '✕ Close' : `+ New ${MODE_DEF[m].noun}`}
                </button>
              ))}
            </div>
          </div>
        )}

        {!hideFilter && (
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
            <div className="type-seg">
              {CHART_OF_ACCOUNTS_VIEWS.map((v) => (
                <button key={v.key} className={`type-seg-btn${viewFilter === v.key ? ' on' : ''}`} onClick={() => setViewFilter(v.key)}>
                  {v.label}
                </button>
              ))}
            </div>
            <div className="chip">
              {viewFilter === 'all' ? rows.length : flatRows.length} {viewLabel}
            </div>
          </div>
        )}

        {helpText && viewFilter === 'all' && (
          <div className="muted" style={{ fontSize: 11.5 }}>
            {helpText}
          </div>
        )}

        <div className="ledger-browser-grid" style={{ flex: 1, minHeight: 0 }}>
          <div className="list-card compact" style={{ minHeight: 0, overflow: 'auto' }}>
            <table className="acc-tree">
              <thead>
                <tr>
                  <th>Chart of accounts</th>
                  <th>Under</th>
                  <th>Type</th>
                </tr>
              </thead>
              <tbody>
                {viewFilter === 'all'
                  ? tree.map((root) => (
                      <TreeRows key={root.a.id} node={root} depth={0} selectedId={selectedId} expanded={expanded} onSelect={openView} onToggle={toggle} />
                    ))
                  : flatRows.map((a) => (
                      <AccountRow key={a.id} a={a} selectedId={selectedId} onSelect={openView} />
                    ))}
                {rows.length === 0 && (
                  <tr>
                    <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {emptyText ?? 'No accounts yet.'}
                    </td>
                  </tr>
                )}
                {rows.length > 0 && viewFilter !== 'all' && flatRows.length === 0 && (
                  <tr>
                    <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      No {viewLabel.toLowerCase()} yet.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
          {form()}
        </div>
      </div>
    </>
  );
});
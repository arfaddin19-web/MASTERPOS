import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createAccount, deleteAccount, listAccounts, seedDefaultAccounts } from '../../api/accounting';
import type { AccountType, ChartOfAccountDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';

const TYPES: AccountType[] = ['Asset', 'Liability', 'Equity', 'Income', 'Expense'];

const SECTION_ORDER = ['Asset', 'Liability', 'Equity', 'Expense', 'Income'];
const SECTION_LABELS: Record<string, string> = {
  Asset: 'Assets',
  Liability: 'Liabilities',
  Equity: 'Capital',
  Expense: 'Expenses',
  Income: 'Income',
};

interface TreeNode {
  account: ChartOfAccountDto;
  children: TreeNode[];
}

function buildTree(accounts: ChartOfAccountDto[]): Map<string, TreeNode[]> {
  const nodes = new Map<string, TreeNode>();
  for (const a of accounts) nodes.set(a.id, { account: a, children: [] });
  const roots = new Map<string, TreeNode[]>();
  for (const n of nodes.values()) {
    const parentId = n.account.parentAccountId;
    if (parentId && nodes.has(parentId)) nodes.get(parentId)!.children.push(n);
    else {
      const type = n.account.accountType;
      if (!roots.has(type)) roots.set(type, []);
      roots.get(type)!.push(n);
    }
  }
  for (const list of roots.values()) list.sort((x, y) => x.account.name.localeCompare(y.account.name));
  return roots;
}

function Section({
  rootNode,
  onCreateChild,
  onDelete,
}: {
  rootNode: TreeNode;
  onCreateChild: (parentId: string) => void;
  onDelete: (a: ChartOfAccountDto) => void;
}) {
  return <AccountRow node={rootNode} depth={0} onCreateChild={onCreateChild} onDelete={onDelete} />;
}

function AccountRow({
  node,
  depth,
  onCreateChild,
  onDelete,
}: {
  node: TreeNode;
  depth: number;
  onCreateChild: (parentId: string) => void;
  onDelete: (a: ChartOfAccountDto) => void;
}) {
  const account = node.account;
  const canDelete = !account.isSystemAccount && account.parentAccountId != null;
  return (
    <>
      <tr>
        <td
          style={{
            color: 'var(--text)',
            paddingLeft: depth === 0 ? 8 : 18 + depth * 18,
            fontWeight: depth < 2 ? (depth === 0 ? 600 : 500) : 400,
          }}
        >
          {depth > 0 && <span style={{ color: 'var(--text-faint)', marginRight: 8 }}>↳</span>}
          {account.name}
          {account.isSystemAccount && <span className="badge badge-gold" style={{ marginLeft: 6 }}>System</span>}
        </td>
        <td style={{ color: depth === 0 ? 'var(--text)' : 'var(--text-faint)' }}>{depth === 0 ? SECTION_LABELS[account.accountType] ?? account.accountType : ''}</td>
        <td>
          {canDelete ? (
            <button className="close-x" onClick={() => onDelete(account)} title={`Delete ${account.name}`}>
              ✕
            </button>
          ) : (
            <button className="btn-link" onClick={() => onCreateChild(account.id)}>
              + Add
            </button>
          )}
        </td>
      </tr>
      {node.children.map((child) => (
        <AccountRow key={child.account.id} node={child} depth={depth + 1} onCreateChild={onCreateChild} onDelete={onDelete} />
      ))}
    </>
  );
}

export function ChartOfAccountsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [name, setName] = useState('');
  const [accountType, setAccountType] = useState<AccountType>('Asset');
  const [parentAccountId, setParentAccountId] = useState('');

  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const accounts = accountsQuery.data ?? [];

  const seedMutation = useMutation({
    mutationFn: seedDefaultAccounts,
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed('Default chart of accounts created.');
    },
    onError: fail,
  });

  const createMutation = useMutation({
    mutationFn: () => {
      if (!name.trim()) throw new Error('Account name is required.');
      return createAccount({ name: name.trim(), accountType, parentAccountId: parentAccountId || null });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed('Account created.');
      setName('');
      setParentAccountId('');
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => deleteAccount(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['chart-of-accounts'] });
      succeed('Account deleted.');
    },
    onError: fail,
  });

  const tree = buildTree(accounts);
  const parentOptions = accounts.filter((a) => a.parentAccountId == null);

  function openCreate(parentId?: string) {
    const parent = parentId ? accounts.find((a) => a.id === parentId) : undefined;
    if (parent) setAccountType(parent.accountType as AccountType);
    setParentAccountId(parentId ?? '');
    setName('');
  }
  function submitCreate() {
    if (parentAccountId) {
      const parent = accounts.find((a) => a.id === parentAccountId);
      if (parent && accountType !== parent.accountType) setAccountType(parent.accountType as AccountType);
    }
    createMutation.mutate();
  }

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="toolbar">
        <div className="chip">{accounts.length} Accounts</div>
        <button className="btn btn-ghost" disabled={seedMutation.isPending} onClick={() => seedMutation.mutate()}>
          {seedMutation.isPending ? <span className="spinner" /> : 'Reset Defaults'}
        </button>
      </div>
      <div className="two-col">
        <div className="list-card">
          <div className="form-card-title" style={{ padding: '8px 12px', margin: 0 }}>Chart of Accounts</div>
          <table style={{ borderTop: '1px solid var(--border)' }}>
            <thead>
              <tr>
                <th>Ledger</th>
                <th>Group</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {SECTION_ORDER.flatMap((type) => {
                const roots = tree.get(type) ?? [];
                if (roots.length === 0) return [];
                return roots.map((root) => (
                  <Section key={root.account.id} rootNode={root} onCreateChild={openCreate} onDelete={(a) => { if (window.confirm(`Delete "${a.name}"?`)) deleteMutation.mutate(a.id); }} />
                ));
              })}
            </tbody>
          </table>
          {accounts.length === 0 && (
            <div className="muted" style={{ textAlign: 'center', padding: 30 }}>
              No accounts yet — click “Reset Defaults” to create the standard chart of accounts.
            </div>
          )}
        </div>
        <div className="form-card">
          <div className="form-card-title">New Account</div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="field">
            <label>Parent Group</label>
            <select className="input" value={parentAccountId} onChange={(e) => setParentAccountId(e.target.value)}>
              <option value="">— Top Level —</option>
              {parentOptions.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label>Type</label>
            <select className="input" value={accountType} onChange={(e) => setAccountType(e.target.value as AccountType)}>
              {TYPES.map((t) => (
                <option key={t} value={t}>
                  {t}
                </option>
              ))}
            </select>
          </div>
          <button className="btn btn-primary btn-block" disabled={createMutation.isPending} onClick={submitCreate}>
            {createMutation.isPending ? <span className="spinner" /> : 'Create Account'}
          </button>
        </div>
      </div>
    </>
  );
}

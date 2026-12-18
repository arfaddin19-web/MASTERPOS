import { useEffect, useMemo, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  createCategory,
  createGroup,
  createProduct,
  createUnit,
  deleteProduct,
  deleteProductImage,
  getProduct,
  getProductBom,
  listCategories,
  listGroups,
  listProducts,
  listUnits,
  listWarehouses,
  setProductBom,
  updateProduct,
  uploadProductImage,
} from '../../api/masters';
import type { ProductDto, ProductType } from '../../api/types';
import { ProductImage } from '../../components/ProductImage';
import { BranchEmptyHint } from '../../components/BranchEmptyHint';
import { Switch, useBanner, Banner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';
import { apiErrorMessage, isApiStatus } from '../../api/client';
import { getCompanyProfile } from '../../api/settings';
import { getBalances } from '../../api/inventory';
import { formatRs } from '../../lib/format';

const TYPES: ProductType[] = ['Inventory', 'Service', 'Consumable', 'Raw'];
const TYPE_LABELS: Record<ProductType, string> = {
  Inventory: 'Inventory',
  Service: 'Service',
  Consumable: 'Consumable',
  Raw: 'Raw',
};
const TYPE_CHIP: Record<ProductType, string> = {
  Inventory: 'inventory',
  Service: 'service',
  Consumable: 'consumable',
  Raw: 'raw',
};
const KOT_STATIONS = ['None', 'Kitchen', 'Bar'] as const;

const isStockType = (t: ProductType) => t === 'Inventory' || t === 'Raw' || t === 'Consumable';
const showsStock = (t: ProductType) => t === 'Inventory' || t === 'Raw';

const editBtnStyle: React.CSSProperties = {
  padding: '3px 9px',
  borderRadius: 6,
  fontSize: 11,
  fontWeight: 600,
  border: '1px solid var(--border)',
  cursor: 'pointer',
  background: 'var(--surface)',
  color: 'var(--text-dim)',
};

interface ConversionRow {
  unitId: string;
  factor: string;
  key: string;
}

interface BomLine {
  key: string;
  componentProductId: string;
  componentProductName: string;
  unitName: string;
  quantity: string;
}

interface FormState {
  name: string;
  itemCode: string;
  productType: ProductType;
  categoryId: string;
  groupId: string;
  unitId: string;
  defaultWarehouseId: string;
  barcode: string;
  purchasePrice: string;
  salePrice: string;
  isVatApplicable: boolean;
  reorderLevel: string;
  kotStation: (typeof KOT_STATIONS)[number];
  prepTimeMinutes: string;
  trackInPos: boolean;
  isActive: boolean;
  isRecipe: boolean;
  isOnlineVisible: boolean;
  onlineDescription: string;
  useConversions: boolean;
  conversions: ConversionRow[];
  imagePath: string | null;
  imageFile: File | null;
  removeImage: boolean;
}

function blankForm(defWarehouseId = ''): FormState {
  return {
    name: '',
    itemCode: '',
    productType: 'Inventory',
    categoryId: '',
    groupId: '',
    unitId: '',
    defaultWarehouseId: defWarehouseId,
    barcode: '',
    purchasePrice: '',
    salePrice: '',
    isVatApplicable: true,
    reorderLevel: '0',
    kotStation: 'None',
    prepTimeMinutes: '',
    trackInPos: true,
    isActive: true,
    isRecipe: false,
    isOnlineVisible: false,
    onlineDescription: '',
    useConversions: true,
    conversions: [],
    imagePath: null,
    imageFile: null,
    removeImage: false,
  };
}

function toForm(p: ProductDto): FormState {
  return {
    name: p.name,
    itemCode: p.itemCode ?? '',
    productType: p.productType,
    categoryId: p.categoryId ?? '',
    groupId: p.groupId ?? '',
    unitId: p.unitId,
    defaultWarehouseId: p.defaultWarehouseId ?? '',
    barcode: p.barcode ?? '',
    purchasePrice: String(p.purchasePrice),
    salePrice: String(p.salePrice),
    isVatApplicable: p.isVatApplicable,
    reorderLevel: String(p.reorderLevel),
    kotStation: (p.kotStation ?? 'None') as (typeof KOT_STATIONS)[number],
    prepTimeMinutes: p.prepTimeMinutes != null ? String(p.prepTimeMinutes) : '',
    trackInPos: p.trackInPos,
    isActive: p.isActive,
    isRecipe: p.isRecipe,
    isOnlineVisible: p.isOnlineVisible ?? false,
    onlineDescription: p.onlineDescription ?? '',
    useConversions: (p.unitConversions?.length ?? 0) > 0,
    conversions: (p.unitConversions ?? []).map((c) => ({ unitId: c.unitId, factor: String(c.factor), key: c.unitId })),
    imagePath: p.imagePath,
    imageFile: null,
    removeImage: false,
  };
}

const num = (s: string): number | null => (s === '' || Number.isNaN(Number(s)) ? null : Number(s));

type PaneMode = 'list' | 'view' | 'edit' | 'new';

export function ProductsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();

  const [search, setSearch] = useState('');
  const [mode, setMode] = useState<PaneMode>('list');
  const [activeId, setActiveId] = useState<string | null>(null);
  const [form, setForm] = useState<FormState>(blankForm());
  const [bomLines, setBomLines] = useState<BomLine[]>([]);
  const [lockMsg, setLockMsg] = useState<string | null>(null);
  const lockTimer = useRef<number | undefined>(undefined);
  const [typeFilter, setTypeFilter] = useState('');
  const [catFilter, setCatFilter] = useState('');
  const [grpFilter, setGrpFilter] = useState('');

  const lockFlash = (label: string) => {
    setLockMsg(label);
    window.clearTimeout(lockTimer.current);
    lockTimer.current = window.setTimeout(() => setLockMsg(null), 3000);
  };
  const lockNote = (label: string) => (locked === true && lockMsg === label ? <div className="locknote">Transaction exists — this can't be edited</div> : null);

  const productsQuery = useQuery({ queryKey: ['masters-products'], queryFn: () => listProducts() });
  const rawQuery = useQuery({ queryKey: ['masters-products-raw'], queryFn: () => listProducts({ productType: 'Raw' }) });
  const categoriesQuery = useQuery({ queryKey: ['categories'], queryFn: listCategories });
  const groupsQuery = useQuery({ queryKey: ['groups'], queryFn: listGroups });
  const unitsQuery = useQuery({ queryKey: ['units'], queryFn: listUnits });
  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: listWarehouses });
  const balancesQuery = useQuery({ queryKey: ['stock-balances'], queryFn: () => getBalances() });
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const autoGen = profileQuery.data?.autoGenerateItemCode ?? true;
  const isPanCompany = (profileQuery.data?.taxRegistrationType ?? 'Vat') === 'Pan';

  const stockByProduct = useMemo(() => {
    const m = new Map<string, number>();
    for (const b of balancesQuery.data ?? []) m.set(b.productId, (m.get(b.productId) ?? 0) + b.balance);
    return m;
  }, [balancesQuery.data]);

  const ingredientCandidates = useMemo(() => (rawQuery.data ?? []).filter((p) => p.isActive), [rawQuery.data]);

  const bomCost = useMemo(() => {
    if (form.productType !== 'Service') return null;
    const priceOf = new Map((productsQuery.data ?? []).map((p) => [p.id, p.purchasePrice]));
    let total = 0;
    for (const l of bomLines) {
      if (!l.componentProductId || l.quantity === '') continue;
      total += (priceOf.get(l.componentProductId) ?? 0) * Number(l.quantity);
    }
    return Math.round(total * 100) / 100;
  }, [form.productType, bomLines, productsQuery.data]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    const qn = num(q);
    return (productsQuery.data ?? []).filter((p) => {
      if (typeFilter && p.productType !== typeFilter) return false;
      if (catFilter && p.categoryId !== catFilter) return false;
      if (grpFilter && p.groupId !== grpFilter) return false;
      if (!q) return true;
      const hitName = p.name.toLowerCase().includes(q);
      const hitCode = (p.itemCode ?? '').toLowerCase().includes(q);
      const hitBarcode = (p.barcode ?? '').toLowerCase().includes(q);
      const hitPrice = qn !== null && (p.purchasePrice === qn || p.salePrice === qn);
      return hitName || hitCode || hitBarcode || hitPrice;
    });
  }, [productsQuery.data, search, typeFilter, catFilter, grpFilter]);

  const catCounts = useMemo(() => {
    const m = new Map<string, number>();
    for (const p of productsQuery.data ?? []) {
      m.set(p.categoryId ?? '', (m.get(p.categoryId ?? '') ?? 0) + 1);
    }
    return m;
  }, [productsQuery.data]);

  const grpCounts = useMemo(() => {
    const m = new Map<string, number>();
    for (const p of productsQuery.data ?? []) {
      m.set(p.groupId ?? '', (m.get(p.groupId ?? '') ?? 0) + 1);
    }
    return m;
  }, [productsQuery.data]);

  const selected = (productsQuery.data ?? []).find((p) => p.id === activeId) ?? null;
  const isCreate = mode === 'new';
  const locked = mode === 'edit' && !!selected?.hasTransactions;

  const autoCodePreview = useMemo(() => {
    if (!autoGen || !form.groupId) return '';
    const g = (groupsQuery.data ?? []).find((x) => x.id === form.groupId);
    if (!g) return '';
    const prefix = `${g.code}.`;
    const maxSeq = (productsQuery.data ?? [])
      .filter((p) => p.groupId === form.groupId && p.itemCode?.startsWith(prefix))
      .map((p) => {
        const n = Number(p.itemCode!.slice(prefix.length));
        return Number.isFinite(n) ? n : 0;
      })
      .reduce((a, b) => Math.max(a, b), 0);
    return `${prefix}${maxSeq + 1}`;
  }, [autoGen, form.groupId, groupsQuery.data, productsQuery.data]);

  function invalidateAll() {
    queryClient.invalidateQueries({ queryKey: ['masters-products'] });
    queryClient.invalidateQueries({ queryKey: ['masters-products-raw'] });
    queryClient.invalidateQueries({ queryKey: ['products'] });
  }

  function loadFor(product: ProductDto) {
    setForm({ ...toForm(product), isVatApplicable: isPanCompany ? false : product.isVatApplicable });
    if (product.productType === 'Service' && product.isRecipe) {
      getProductBom(product.id)
        .then((lines) => setBomLines(lines.map((l) => ({ ...l, quantity: String(l.quantity), key: l.componentProductId }))))
        .catch(() => setBomLines([]));
    } else {
      setBomLines([]);
    }
  }

  function openView(id: string) {
    const product = (productsQuery.data ?? []).find((p) => p.id === id);
    if (!product) return;
    setActiveId(id);
    setMode('view');
    loadFor(product);
    clear();
  }

  function openEdit(id: string) {
    const product = (productsQuery.data ?? []).find((p) => p.id === id);
    if (!product) return;
    setActiveId(id);
    setMode('edit');
    loadFor(product);
    clear();
  }

  const pickDefaultWarehouse = () => {
    const ws = warehousesQuery.data ?? [];
    const def = ws.find((w) => w.isDefault) ?? ws[0];
    return def?.id ?? '';
  };

  function goToList() {
    setMode('list');
    setActiveId(null);
    setForm(blankForm());
    setBomLines([]);
    setLockMsg(null);
  }

  function startNew() {
    setActiveId(null);
    setMode('new');
    setForm({ ...blankForm(pickDefaultWarehouse()), isVatApplicable: isPanCompany ? false : true });
    setBomLines([]);
    clear();
  }

  function resetForm() {
    if (isCreate) {
      setForm({ ...blankForm(pickDefaultWarehouse()), isVatApplicable: isPanCompany ? false : true });
      setBomLines([]);
    } else if (selected) {
      loadFor(selected);
    }
    clear();
  }

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.name.trim()) throw new Error('Product name is required.');
      if (!form.unitId) throw new Error('Select a unit.');
      if (autoGen && isCreate && !form.groupId) throw new Error('Select a group — the item code is generated from the group.');
      if (!autoGen && isCreate && !form.itemCode.trim()) throw new Error('Item code is required — enter a unique code.');
      const payload = {
        name: form.name.trim(),
        itemCode: autoGen ? null : form.itemCode.trim() || null,
        productType: form.productType,
        categoryId: form.categoryId || null,
        groupId: form.groupId || null,
        unitId: form.unitId,
        defaultWarehouseId: form.defaultWarehouseId || null,
        barcode: form.barcode.trim() || null,
        purchasePrice: form.productType === 'Service' && bomCost !== null ? bomCost : Number(form.purchasePrice) || 0,
        salePrice: Number(form.salePrice) || 0,
        isVatApplicable: isPanCompany ? false : form.isVatApplicable,
        reorderLevel: Number(form.reorderLevel) || 0,
        kotStation: form.kotStation === 'None' ? null : (form.kotStation as 'Kitchen' | 'Bar'),
        prepTimeMinutes: form.prepTimeMinutes ? Number(form.prepTimeMinutes) : null,
        trackInPos: form.trackInPos,
        isActive: form.isActive,
        isRecipe: form.productType === 'Service' ? form.isRecipe : false,
        isOnlineVisible: form.isOnlineVisible,
        onlineDescription: form.onlineDescription.trim() || null,
        unitConversions:
          isStockType(form.productType) && form.useConversions
            ? form.conversions
                .filter((c) => c.unitId && c.factor)
                .map((c) => ({ unitId: c.unitId, factor: Number(c.factor) }))
            : [],
      };
      // An item that already has transaction history is frozen field-by-field
      // server-side, and the picture + the recipe are saved RIGHT AFTER this
      // call — so a refused update used to take them down with it. That is the
      // reported bug: "an item with transactions can't upload a picture or
      // enter a BOM". The picture and BOM endpoints are separate and are never
      // frozen, so on that ONE status we fall back to the server's own copy of
      // the product and still save them; every other failure (validation,
      // permission, network) throws exactly as before.
      let saved: ProductDto;
      let frozenNote: string | null = null;
      if (isCreate) {
        saved = await createProduct(payload);
      } else {
        try {
          saved = await updateProduct(activeId!, payload);
        } catch (err) {
          const frozen = isApiStatus(err, 409) && /transaction history/i.test(apiErrorMessage(err));
          if (!locked || !frozen) throw err;
          frozenNote = apiErrorMessage(err);
          saved = await getProduct(activeId!);
        }
      }
      invalidateAll();
      if (saved.productType === 'Service' && saved.isRecipe) {
        const lines = bomLines
          .filter((l) => l.componentProductId && l.quantity !== '' && Number(l.quantity) > 0)
          .map((l) => ({ componentProductId: l.componentProductId, quantity: Number(l.quantity) }));
        await setProductBom(saved.id, lines);
      }
      // The picture rides along with the save: uploading right after create/update
      // means one click and one "saved" banner, no separate save step for the photo.
      let result: ProductDto = saved;
      if (form.imageFile) {
        result = await uploadProductImage(saved.id, form.imageFile);
      } else if (form.removeImage && form.imagePath) {
        result = await deleteProductImage(saved.id);
      }
      if (result !== saved) invalidateAll();
      return { saved: result, frozenNote };
    },
    onSuccess: ({ saved, frozenNote }) => {
      succeed(
        frozenNote
          ? `${saved.name}: picture and recipe saved. ${frozenNote}`
          : `${saved.name} saved.`,
      );
      goToList();
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteProduct(activeId!),
    onSuccess: () => {
      invalidateAll();
      succeed('Product deleted.');
      goToList();
    },
    onError: fail,
  });

  async function quickAddCategory() {
    const name = window.prompt('New category name');
    if (!name?.trim()) return;
    try {
      const created = await createCategory(name.trim());
      await queryClient.invalidateQueries({ queryKey: ['categories'] });
      setForm((f) => ({ ...f, categoryId: created.id }));
    } catch (err) {
      fail(err);
    }
  }
  async function quickAddGroup() {
    const name = window.prompt('New group name');
    if (!name?.trim()) return;
    try {
      const created = await createGroup(name.trim());
      await queryClient.invalidateQueries({ queryKey: ['groups'] });
      setForm((f) => ({ ...f, groupId: created.id }));
    } catch (err) {
      fail(err);
    }
  }
  async function quickAddUnit() {
    const name = window.prompt('New unit name (e.g. Plate, Kg)');
    if (!name?.trim()) return;
    try {
      const created = await createUnit(name.trim());
      await queryClient.invalidateQueries({ queryKey: ['units'] });
      setForm((f) => ({ ...f, unitId: created.id }));
    } catch (err) {
      fail(err);
    }
  }

  function addBomRow() {
    setBomLines((rows) => [...rows, { componentProductId: '', componentProductName: '', unitName: '', quantity: '', key: `new-${rows.length}-${Date.now()}` }]);
  }
  function updateBomRow(key: string, patch: Partial<BomLine>) {
    setBomLines((rows) =>
      rows.map((r) => {
        if (r.key !== key) return r;
        const next = { ...r, ...patch };
        if (patch.componentProductId) {
          const prod = ingredientCandidates.find((p) => p.id === patch.componentProductId);
          if (prod) next.unitName = prod.unitName;
        }
        return next;
      }),
    );
  }
  function removeBomRow(key: string) {
    setBomLines((rows) => rows.filter((r) => r.key !== key));
  }

  function addConversionRow() {
    setForm((f) => ({ ...f, conversions: [...f.conversions, { unitId: '', factor: '', key: `new-${f.conversions.length}-${Date.now()}` }] }));
  }
  function updateConversionRow(key: string, patch: Partial<ConversionRow>) {
    setForm((f) => ({ ...f, conversions: f.conversions.map((c) => (c.key === key ? { ...c, ...patch } : c)) }));
  }
  function removeConversionRow(key: string) {
    setForm((f) => ({ ...f, conversions: f.conversions.filter((c) => c.key !== key) }));
  }

  function handleTypeChange(t: ProductType) {
    setForm((f) => {
      const next: FormState = { ...f, productType: t, isRecipe: t === 'Service' ? f.isRecipe : false, useConversions: isStockType(t) ? f.useConversions || f.conversions.length > 0 : false };
      if (t === 'Raw' || t === 'Consumable') next.trackInPos = false;
      if (t === 'Inventory' || t === 'Service') next.trackInPos = true;
      if (t === 'Raw') {
        next.kotStation = 'None';
        next.salePrice = '';
      }
      return next;
    });
  }

  const baseUnitName = form.unitId ? (unitsQuery.data ?? []).find((u) => u.id === form.unitId)?.name ?? 'base unit' : 'base unit';

  const pendingImageUrl = useMemo(
    () => (form.imageFile ? URL.createObjectURL(form.imageFile) : null),
    [form.imageFile],
  );
  useEffect(
    () => () => {
      if (pendingImageUrl) URL.revokeObjectURL(pendingImageUrl);
    },
    [pendingImageUrl],
  );

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}
      <div className="search-toolbar masters-products-toolbar" style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
        <div className="search-pill" style={{ width: 280, flex: '1 1 220px', maxWidth: 400 }}>
          <input placeholder="Search by item code, name or price…" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <select className="input" style={{ width: 150, flex: 'none' }} value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)}>
          <option value="">All types</option>
          {TYPES.map((t) => (
            <option key={t} value={t}>
              {TYPE_LABELS[t]}
            </option>
          ))}
        </select>
        <select className="input" style={{ width: 190, flex: 'none' }} value={catFilter} onChange={(e) => setCatFilter(e.target.value)}>
          <option value="">All categories ({productsQuery.data?.length ?? 0})</option>
          {(categoriesQuery.data ?? []).map((c) => (
            <option key={c.id} value={c.id}>
              {c.name} ({catCounts.get(c.id) ?? 0})
            </option>
          ))}
        </select>
        <select className="input" style={{ width: 190, flex: 'none' }} value={grpFilter} onChange={(e) => setGrpFilter(e.target.value)}>
          <option value="">All groups ({productsQuery.data?.length ?? 0})</option>
          {(groupsQuery.data ?? []).map((g) => (
            <option key={g.id} value={g.id}>
              {g.name} ({grpCounts.get(g.id) ?? 0})
            </option>
          ))}
        </select>
        <button className="btn btn-primary" onClick={startNew}>
          + New Product
        </button>
      </div>

      <div className="split">
        <div className="list-card">
          {productsQuery.isLoading ? (
            <div className="empty-state">
              <span className="spinner" />
            </div>
          ) : (
            <table className="list-compact">
              <thead>
                <tr>
                  <th style={{ width: 52 }}></th>
                  <th>Item Code</th>
                  <th>Product</th>
                  <th>Unit</th>
                  <th>Type</th>
                  <th style={{ textAlign: 'right' }}>Purchase Price</th>
                  <th style={{ textAlign: 'right' }}>Sale Price</th>
                  <th style={{ textAlign: 'right' }}>Stock</th>
                  <th style={{ width: 60 }}></th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((p) => (
                  <tr key={p.id} className={`row-clickable${p.id === activeId && mode !== 'new' ? ' row-selected' : ''}`} onClick={() => openView(p.id)}>
                    <td>
                      <ProductImage productId={p.id} imagePath={p.imagePath} className="thumb thumb-empty" />
                    </td>
                    <td>
                      <span className="mono">{p.itemCode ?? ''}</span>
                    </td>
                    <td>
                      <div className="pname">{p.name}</div>
                    </td>
                    <td>{p.unitName}</td>
                    <td>
                      <span className={`type-chip ${TYPE_CHIP[p.productType]}`}>{TYPE_LABELS[p.productType]}</span>
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(p.purchasePrice)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(p.salePrice)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {showsStock(p.productType) ? (stockByProduct.get(p.id) ?? 0) : '—'}
                    </td>
                    <td>
                      <button className="btn" style={editBtnStyle} onClick={(e) => { e.stopPropagation(); openEdit(p.id); }}>
                        Edit
                      </button>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={9} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {(productsQuery.data ?? []).length === 0 ? (
                        <BranchEmptyHint
                          empty
                          hasRows={false}
                          what="items"
                          cta="Add them with + New Product"
                        />
                      ) : (
                        'No products match.'
                      )}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          )}
        </div>

        {mode === 'list' ? (
          <div className="form-card compact" style={{ alignItems: 'center', justifyContent: 'center', display: 'flex', minHeight: 200 }}>
            <p className="muted">Select a product to view it, or click + New Product to add one.</p>
          </div>
        ) : mode === 'view' && selected ? (
          <div className="form-card compact">
            <div className="form-head">
              <div className="form-card-title">Product</div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                {showsStock(selected.productType) && (
                  <div className="stock-badge">
                    <span className="stock-badge-label">Stock</span>
                    <span className="tabular">{stockByProduct.get(selected.id) ?? 0}</span>
                  </div>
                )}
                <button className="close-x" onClick={() => setMode('list')} title="Close">
                  ✕
                </button>
              </div>
            </div>
            <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 2 }}>
              <span className={`type-chip ${TYPE_CHIP[selected.productType]}`}>{TYPE_LABELS[selected.productType]}</span>
            </div>
            <div className="view-name">{selected.name}</div>
            <div className="mono" style={{ margin: '2px 0 12px' }}>{selected.itemCode ?? ''}</div>

            {selected.imagePath && (
              <div style={{ display: 'flex', justifyContent: 'center' }}>
                <ProductImage productId={selected.id} imagePath={selected.imagePath} className="thumb thumb-empty" style={{ width: 150, height: 150, borderRadius: 12, margin: '2px 0 10px' }} />
              </div>
            )}

            <div className="view-grid">
              <div><span className="view-label">Group</span><div>{selected.groupName ?? '—'}</div></div>
              <div><span className="view-label">Category</span><div>{selected.categoryName ?? '—'}</div></div>
              <div><span className="view-label">Unit</span><div>{selected.unitName}</div></div>
              <div><span className="view-label">KOT Station</span><div>{selected.kotStation ?? 'None'}</div></div>
              <div><span className="view-label">Purchase Price</span><div className="tabular">{formatRs(selected.purchasePrice)}</div></div>
              <div><span className="view-label">Sale Price</span><div className="tabular">{formatRs(selected.salePrice)}</div></div>
              {!isPanCompany && <div><span className="view-label">VAT</span><div>{selected.isVatApplicable ? 'Charged' : 'Exempt'}</div></div>}
              <div><span className="view-label">Reorder Level</span><div>{isStockType(selected.productType) ? selected.reorderLevel : '—'}</div></div>
              <div><span className="view-label">Default Warehouse</span><div>{selected.defaultWarehouseName ?? '—'}</div></div>
              <div><span className="view-label">Enable in POS</span><div>{selected.trackInPos ? 'Yes' : 'No'}</div></div>
              <div><span className="view-label">Active</span><div>{selected.isActive ? 'Yes' : 'No'}</div></div>
              <div><span className="view-label">Show on website</span><div>{selected.isOnlineVisible ? 'Shown' : 'Hidden'}</div></div>
              {selected.onlineDescription && (
                <div><span className="view-label">Website description</span><div>{selected.onlineDescription}</div></div>
              )}
            </div>

            {selected.unitConversions.length > 0 && (
              <div className="bom-card" style={{ marginTop: 12 }}>
                <div className="bom-title">Bulk Units</div>
                {selected.unitConversions.map((c) => (
                  <div key={c.unitId} className="bom-row">
                    <div>{c.unitName}</div>
                    <div className="tabular">1 {selected.unitName} × {c.factor}</div>
                  </div>
                ))}
              </div>
            )}

            {selected.productType === 'Service' && selected.isRecipe && (
              <div className="bom-card" style={{ marginTop: 12 }}>
                <div className="bom-title">Recipe · Bill of Materials</div>
                <div className="bom-row" style={{ color: 'var(--text-faint)', fontSize: 10, textTransform: 'uppercase', letterSpacing: '.3px' }}>
                  <div>Ingredient</div>
                  <div>Qty</div>
                  <div>Unit</div>
                </div>
                {bomLines.map((l) => (
                  <div className="bom-row" key={l.componentProductId}>
                    <div>{l.componentProductName}</div>
                    <div className="tabular">{l.quantity}</div>
                    <div>{l.unitName}</div>
                  </div>
                ))}
              </div>
            )}

            <div className="form-foot">
              <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={() => openEdit(selected.id)}>
                Edit
              </button>
            </div>
          </div>
        ) : (
          <div className="form-card compact">
            <div className="form-head">
              <div className="form-card-title">{isCreate ? 'New Product' : 'Edit Product'}</div>
              {!isCreate && (
                <button className="close-x" onClick={() => setMode('view')} title="Close">
                  ✕
                </button>
              )}
            </div>

            {locked && (
              <p className="muted" style={{ fontSize: 12, margin: '0 0 2px', color: 'var(--danger)' }}>
                Name, item code, group, category, unit and type are locked because this product has transactions.
                Picture, recipe, prices and POS settings can still be changed.
              </p>
            )}

            <div className="frow">
              <div className="field" style={{ flex: 2 }}>
                <label>Group {locked && '· locked'}</label>
                <div className="field-row">
                  <select
                    className="input"
                    value={form.groupId}
                    onChange={(e) => {
                      if (locked) {
                        lockFlash('Group');
                        return;
                      }
                      setForm((f) => ({ ...f, groupId: e.target.value }));
                    }}
                  >
                    <option value="">—</option>
                    {(groupsQuery.data ?? []).map((g) => (
                      <option key={g.id} value={g.id}>
                        {g.name} ({g.code})
                      </option>
                    ))}
                  </select>
                  <button className="quick-add" onClick={quickAddGroup} disabled={locked} title="Quick add group">
                    +
                  </button>
                </div>
                {lockNote('Group')}
              </div>
              <div className="field" style={{ flex: 1, minWidth: 110 }}>
                <label>Item Code {locked && '· locked'}</label>
                {autoGen ? (
                  <div className="disabled-field mono">{isCreate ? (form.groupId ? autoCodePreview : '—') : form.itemCode || '—'}</div>
                ) : (
                  <input
                    className="input mono"
                    value={form.itemCode}
                    readOnly={locked}
                    placeholder="Enter code"
                    onClick={() => locked && lockFlash('Item Code')}
                    onChange={(e) => setForm((f) => ({ ...f, itemCode: e.target.value.toUpperCase() }))}
                  />
                )}
                {lockNote('Item Code')}
              </div>
            </div>

            <div className="field">
              <label>Product Name {locked && '· locked'}</label>
              <input
                className="input"
                value={form.name}
                readOnly={locked}
                onClick={() => locked && lockFlash('Name')}
                onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
              />
              {lockNote('Name')}
            </div>

            <div className="field">
              <label>Picture</label>
              <div style={{ display: 'flex', gap: 12, alignItems: 'center' }}>
                {form.imageFile ? (
                  <img className="thumb" style={{ width: 56, height: 56 }} src={pendingImageUrl ?? undefined} alt="" />
                ) : form.imagePath && !form.removeImage ? (
                  <ProductImage productId={activeId!} imagePath={form.imagePath} className="thumb thumb-empty" style={{ width: 56, height: 56 }} />
                ) : (
                  <div className="thumb thumb-empty" style={{ width: 56, height: 56 }} />
                )}
                <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                  <label className="btn" style={{ ...editBtnStyle, padding: '6px 12px', cursor: 'pointer', textAlign: 'center' }}>
                    {form.imageFile ? 'Choose different…' : 'Upload picture'}
                    <input
                      type="file"
                      accept="image/*"
                      hidden
                      onChange={(e) => {
                        const f = e.target.files?.[0];
                        if (f) setForm((s) => ({ ...s, imageFile: f, removeImage: false }));
                        e.target.value = '';
                      }}
                    />
                  </label>
                  {(form.imageFile || (form.imagePath && !form.removeImage)) && (
                    <button
                      className="btn"
                      style={editBtnStyle}
                      onClick={() => setForm((s) => ({ ...s, imageFile: null, removeImage: s.imagePath ? true : false }))}
                    >
                      Remove
                    </button>
                  )}
                </div>
              </div>
              <p className="muted" style={{ fontSize: 11, margin: '6px 0 0' }}>JPG, PNG, WEBP or GIF, up to 2 MB — saved with the product.</p>
            </div>

            <div className="frow">
              <div className="field">
                <label>Unit {locked && '· locked'}</label>
                <div className="field-row">
                  <select
                    className="input"
                    value={form.unitId}
                    onChange={(e) => {
                      if (locked) {
                        lockFlash('Unit');
                        return;
                      }
                      setForm((f) => ({ ...f, unitId: e.target.value }));
                    }}
                  >
                    <option value="">Select…</option>
                    {(unitsQuery.data ?? []).map((u) => (
                      <option key={u.id} value={u.id}>
                        {u.name}
                      </option>
                    ))}
                  </select>
                  <button className="quick-add" onClick={quickAddUnit} disabled={locked} title="Quick add unit">
                    +
                  </button>
                </div>
                {lockNote('Unit')}
              </div>
              <div className="field">
                <label>Category {locked && '· locked'}</label>
                <div className="field-row">
                  <select
                    className="input"
                    value={form.categoryId}
                    onChange={(e) => {
                      if (locked) {
                        lockFlash('Category');
                        return;
                      }
                      setForm((f) => ({ ...f, categoryId: e.target.value }));
                    }}
                  >
                    <option value="">—</option>
                    {(categoriesQuery.data ?? []).map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name}
                      </option>
                    ))}
                  </select>
                  <button className="quick-add" onClick={quickAddCategory} disabled={locked} title="Quick add category">
                    +
                  </button>
                </div>
                {lockNote('Category')}
              </div>
            </div>

            <div className="field">
              <label>Type {locked && '· locked'}</label>
              <div className="type-seg">
                {TYPES.map((t) => (
                  <button
                    key={t}
                    className={`type-seg-btn${form.productType === t ? ' on' : ''}`}
                    onClick={() => {
                      if (locked) {
                        lockFlash('Type');
                        return;
                      }
                      handleTypeChange(t);
                    }}
                  >
                    {TYPE_LABELS[t]}
                  </button>
                ))}
              </div>
              {lockNote('Type')}
            </div>

            <div className="field">
              <label>KOT Station {form.productType === 'Raw' && '· locked'}</label>
              <select className="input" value={form.kotStation} disabled={form.productType === 'Raw'} onChange={(e) => setForm((f) => ({ ...f, kotStation: e.target.value as (typeof KOT_STATIONS)[number] }))}>
                {KOT_STATIONS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
              {form.productType === 'Raw' && (
                <p className="muted" style={{ fontSize: 11, margin: '4px 0 0' }}>Raw ingredients aren't shown at the POS — no KOT station.</p>
              )}
            </div>

            <div className="frow">
              <div className="field">
                <label>Purchase Price {form.productType === 'Service' && '· cost from recipe'}</label>
                {form.productType === 'Service' ? (
                  <div className="disabled-field tabular">{formatRs(bomCost ?? 0)}</div>
                ) : (
                  <input className="input" type="number" step="0.01" placeholder="0.00" value={form.purchasePrice} onChange={(e) => setForm((f) => ({ ...f, purchasePrice: e.target.value }))} />
                )}
              </div>
              <div className="field">
                <label>Sale Price {form.productType === 'Raw' && '· locked'}</label>
                {form.productType === 'Raw' ? (
                  <div className="disabled-field" style={{ minHeight: 36 }}>Not sold at POS — Raw ingredient</div>
                ) : (
                  <input className="input" type="number" step="0.01" placeholder="0.00" value={form.salePrice} onChange={(e) => setForm((f) => ({ ...f, salePrice: e.target.value }))} />
                )}
              </div>
            </div>

            <div className="frow">
              <div className="field">
                {isPanCompany ? (
                  <div className="disabled-field" style={{ minHeight: 36 }}>
                    Company is PAN-registered — VAT does not apply to products.
                  </div>
                ) : (
                  <>
                    <label>VAT Applicable</label>
                    <div className="toggle-field">
                      <span>{form.isVatApplicable ? 'Charged' : 'Exempt'}</span>
                      <Switch on={form.isVatApplicable} onToggle={() => setForm((f) => ({ ...f, isVatApplicable: !f.isVatApplicable }))} />
                    </div>
                  </>
                )}
              </div>
              <div className="field">
                <label>Reorder Level</label>
                {isStockType(form.productType) ? (
                  <input className="input" type="number" step="0.001" value={form.reorderLevel} onChange={(e) => setForm((f) => ({ ...f, reorderLevel: e.target.value }))} />
                ) : (
                  <div className="disabled-field">Not applicable</div>
                )}
              </div>
            </div>

            <div className="field">
              <label>Default Warehouse</label>
              <select className="input" value={form.defaultWarehouseId} onChange={(e) => setForm((f) => ({ ...f, defaultWarehouseId: e.target.value }))}>
                <option value="">—</option>
                {(warehousesQuery.data ?? []).map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.name}
                  </option>
                ))}
              </select>
            </div>

            {isStockType(form.productType) && (
              <div className="field">
                <label>Bulk Unit Conversion — for this product only</label>
                <div className="toggle-field">
                  <span>{form.useConversions ? 'On — e.g. 1 Carton = 12 packets for this item' : 'Off — sold only in its base unit'}</span>
                  <Switch on={form.useConversions} onToggle={() => setForm((f) => ({ ...f, useConversions: !f.useConversions }))} />
                </div>
                {form.useConversions && (
                  <div className="bom-card" style={{ marginTop: 8 }}>
                    <p className="muted" style={{ fontSize: 12, margin: '0 0 8px' }}>
                      How many {baseUnitName}(s) equal one of each bulk unit?
                    </p>
                    {form.conversions.map((c) => (
                      <div className="conv-row" key={c.key}>
                        <select className="input" value={c.unitId} onChange={(e) => updateConversionRow(c.key, { unitId: e.target.value })}>
                          <option value="">Select bulk unit…</option>
                          {(unitsQuery.data ?? [])
                            .filter((u) => u.id !== form.unitId)
                            .map((u) => (
                              <option key={u.id} value={u.id}>
                                {u.name}
                              </option>
                            ))}
                        </select>
                        <input className="input" type="number" step="0.001" min="0" placeholder="Factor" value={c.factor} onChange={(e) => updateConversionRow(c.key, { factor: e.target.value })} />
                        <button className="bom-remove" onClick={() => removeConversionRow(c.key)}>
                          ✕
                        </button>
                      </div>
                    ))}
                    <button className="bom-add" onClick={addConversionRow}>
                      + Add Bulk Unit
                    </button>
                  </div>
                )}
              </div>
            )}

            {form.productType === 'Service' && (
              <div className="field">
                <label>BOM (Bill of Materials)</label>
                <div className="toggle-field">
                  <span>{form.isRecipe ? 'On — this is a recipe with ingredients' : 'Off — plain service line'}</span>
                  <Switch on={form.isRecipe} onToggle={() => setForm((f) => ({ ...f, isRecipe: !f.isRecipe }))} />
                </div>
                {form.isRecipe && (
                  <div className="bom-card" style={{ marginTop: 8 }}>
                    <div className="bom-head">
                      <div className="bom-title">Recipe · Bill of Materials (Raw ingredients only)</div>
                    </div>
                    <div className="bom-row" style={{ color: 'var(--text-faint)', fontSize: 10, textTransform: 'uppercase', letterSpacing: '.3px' }}>
                      <div>Ingredient</div>
                      <div>Qty</div>
                      <div>Unit</div>
                      <div></div>
                    </div>
                    {bomLines.map((line) => (
                      <div className="bom-row" key={line.key}>
                        <select className="input" value={line.componentProductId} onChange={(e) => { const id = e.target.value; const prod = (productsQuery.data ?? []).find((p) => p.id === id); updateBomRow(line.key, { componentProductId: id, unitName: prod?.unitName ?? '' }); }}>
                          <option value="">Select ingredient…</option>
                          {ingredientCandidates.map((p) => (
                            <option key={p.id} value={p.id}>
                              {p.name}
                            </option>
                          ))}
                        </select>
                        <input className="input" type="number" step="0.001" min="0" placeholder="Qty" value={line.quantity} onChange={(e) => updateBomRow(line.key, { quantity: e.target.value })} />
                        <input className="input" value={line.unitName} readOnly />
                        <button className="bom-remove" onClick={() => removeBomRow(line.key)}>
                          ✕
                        </button>
                      </div>
                    ))}
                    <button className="bom-add" onClick={addBomRow}>
                      + Add Ingredient
                    </button>
                  </div>
                )}
              </div>
            )}

            <div className="frow">
              <div className="field">
                <label>Enable in POS</label>
                <div className="toggle-field">
                  <span>{form.trackInPos ? 'Yes' : 'No'}</span>
                  <Switch on={form.trackInPos} onToggle={() => setForm((f) => ({ ...f, trackInPos: !f.trackInPos }))} />
                </div>
              </div>
              <div className="field">
                <label>Active</label>
                <div className="toggle-field">
                  <span>{form.isActive ? 'Active' : 'Inactive'}</span>
                  <Switch on={form.isActive} onToggle={() => setForm((f) => ({ ...f, isActive: !f.isActive }))} />
                </div>
              </div>
            </div>

            {/* Website publication: only Active + POS-tracked items ever reach
                GET /api/web/menu, so this tick is the single switch between
                "on the counter" and "on the site". */}
            <div className="frow">
              <div className="field">
                <label>Show on website</label>
                <div className="toggle-field">
                  <span>{form.isOnlineVisible ? 'Shown' : 'Hidden'}</span>
                  <Switch on={form.isOnlineVisible} onToggle={() => setForm((f) => ({ ...f, isOnlineVisible: !f.isOnlineVisible }))} />
                </div>
              </div>
              <div className="field">
                <label>Website description</label>
                <input
                  className="input"
                  type="text"
                  maxLength={300}
                  placeholder="What the customer reads on the site"
                  value={form.onlineDescription}
                  onChange={(e) => setForm((f) => ({ ...f, onlineDescription: e.target.value }))}
                />
              </div>
            </div>

            <div className="form-foot">
              <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending} onClick={() => saveMutation.mutate()}>
                {saveMutation.isPending ? <span className="spinner" /> : 'Save'}
              </button>
              <button className="btn" style={{ flex: 1, justifyContent: 'center' }} onClick={resetForm}>
                Reset
              </button>
              {!isCreate && (
                <button
                  className="btn btn-danger"
                  onClick={() => {
                    confirmDlg.ask(`Delete "${form.name}"? This only works if it has no transaction history.`, () => deleteMutation.mutate());
                  }}
                >
                  Delete
                </button>
              )}
            </div>
          </div>
        )}
      </div>
    </>
  );
}
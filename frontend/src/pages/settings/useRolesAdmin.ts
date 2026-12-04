import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createRole, deleteRole, listRoles, updateRole } from '../../api/auth-admin';
import { PERMISSION_FEATURES, type PermissionDto, type RoleBillingPolicyDto, type RolePermissionInput } from '../../api/types';
import { useBanner } from '../../components/Shared';

export const ACTIONS = ['canView', 'canCreate', 'canEdit', 'canDelete', 'canPrint', 'canApprove'] as const;
export type PermAction = (typeof ACTIONS)[number];
export const ACTION_LABELS: Record<string, string> = { canView: 'View', canCreate: 'New', canEdit: 'Edit', canDelete: 'Delete', canPrint: 'Print', canApprove: 'Approve' };

/** Maps the exhaustive PERMISSION_FEATURES table into permission rows, filling
 *  any page the role is missing with deny-by-default (the backend demands every
 *  feature is present, so the matrix must never silently drop one). */
export function toPermissions(rolePermissions: PermissionDto[]): PermissionDto[] {
  return PERMISSION_FEATURES.map((f) => {
    const found = rolePermissions.find((p) => p.feature === f.feature);
    return {
      module: f.module,
      feature: f.feature,
      canView: found?.canView ?? false,
      canCreate: found?.canCreate ?? false,
      canEdit: found?.canEdit ?? false,
      canDelete: found?.canDelete ?? false,
      canPrint: found?.canPrint ?? false,
      canApprove: found?.canApprove ?? false,
    };
  });
}

function toRolePermissionInputs(permissions: PermissionDto[]): RolePermissionInput[] {
  return permissions.map((p) => ({
    feature: p.feature,
    canView: p.canView,
    canCreate: p.canCreate,
    canEdit: p.canEdit,
    canDelete: p.canDelete,
    canPrint: p.canPrint,
    canApprove: p.canApprove,
  }));
}

export function blankPermissions(): PermissionDto[] {
  return toPermissions([]);
}

export function blankBilling(): RoleBillingPolicyDto {
  return { allowCancelSale: false, allowStaffCredit: false, allowFreeItem: false, allowCredit: false, creditLimit: null, maxDiscountPct: null, maxDiscountAmount: null };
}

/** Shared state for the Roles & Permissions and POS Permissions tabs — lifted
 *  to the page so switching tabs keeps the selected role, its matrix and its
 *  billing policy in sync, and a single save persists both. */
export function useRolesAdmin() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [selectedRoleId, setSelectedRoleId] = useState<string | null>(null);
  const [roleName, setRoleName] = useState('');
  const [permissions, setPermissions] = useState<PermissionDto[]>(blankPermissions);
  const [billing, setBilling] = useState<RoleBillingPolicyDto>(blankBilling);
  const autoSelectedRole = useRef(false);

  const rolesQuery = useQuery({ queryKey: ['roles'], queryFn: listRoles });
  const selectedRole = (rolesQuery.data ?? []).find((r) => r.id === selectedRoleId) ?? null;

  // Land on the first role (normally the seeded system Admin) on first paint —
  // never overriding a later null from "+ New Role".
  useEffect(() => {
    if (!autoSelectedRole.current && rolesQuery.data && rolesQuery.data.length > 0) {
      autoSelectedRole.current = true;
      setSelectedRoleId(rolesQuery.data[0].id);
    }
  }, [rolesQuery.data]);

  useEffect(() => {
    if (selectedRole) {
      setRoleName(selectedRole.name);
      setPermissions(toPermissions(selectedRole.permissions));
      setBilling(selectedRole.billing ?? blankBilling());
    }
  }, [selectedRoleId]); // eslint-disable-line react-hooks/exhaustive-deps

  function startNewRole() {
    setSelectedRoleId(null);
    setRoleName('');
    setPermissions(blankPermissions());
    setBilling(blankBilling());
    clear();
  }

  const saveRoleMutation = useMutation({
    mutationFn: () => {
      if (!roleName.trim()) throw new Error('Role name is required.');
      const request = { name: roleName.trim(), permissions: toRolePermissionInputs(permissions), billing };
      return selectedRoleId ? updateRole(selectedRoleId, request) : createRole(request);
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['roles'] });
      setSelectedRoleId(saved.id);
      succeed(selectedRoleId ? `${saved.name} updated.` : `${saved.name} created.`);
    },
    onError: fail,
  });

  const deleteRoleMutation = useMutation({
    mutationFn: () => deleteRole(selectedRoleId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['roles'] });
      succeed('Role deleted.');
      startNewRole();
    },
    onError: fail,
  });

  // System roles (Admin) can now be edited freely, but never deleted — deleting
  // the Admin role would strip every admin login of its access.
  const isSystemRole = selectedRole?.isSystemRole ?? false;

  function togglePermission(feature: string, action: PermAction) {
    setPermissions((rows) => rows.map((r) => (r.feature === feature ? { ...r, [action]: !r[action] } : r)));
  }

  function setBillingField<K extends keyof RoleBillingPolicyDto>(key: K, value: RoleBillingPolicyDto[K]) {
    setBilling((b) => ({ ...b, [key]: value }));
  }

  return {
    banner,
    clear,
    rolesQuery,
    selectedRoleId,
    setSelectedRoleId,
    roleName,
    setRoleName,
    permissions,
    togglePermission,
    billing,
    setBillingField,
    isSystemRole,
    saveRoleMutation,
    deleteRoleMutation,
    startNewRole,
  };
}

export type RolesAdmin = ReturnType<typeof useRolesAdmin>;
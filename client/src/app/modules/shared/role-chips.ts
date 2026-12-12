export interface RoleFlags {
  isAdmin?: boolean;
  isDeveloper?: boolean;
  isCapOperatiu?: boolean;
  isCapColla?: boolean;
  isSecretariat?: boolean;
  isManteniment?: boolean;
  isGroc?: boolean;
}

export interface RoleChip { label: string; cls: string }

/** Rols visibles per a un voluntari (Admin i Dev no es mostren). */
export function volunteerRoleChips(roles?: RoleFlags | null, isGrocFallback = false): RoleChip[] {
  const chips: RoleChip[] = [];
  if (roles?.isGroc ?? isGrocFallback) chips.push({ label: 'Groc', cls: 'rc-groc' });
  else chips.push({ label: 'Verd', cls: 'rc-verd' });
  if (roles?.isCapColla) chips.push({ label: 'Cap Colla', cls: 'rc-colla' });
  if (roles?.isCapOperatiu) chips.push({ label: 'Cap Operatiu', cls: 'rc-op' });
  if (roles?.isSecretariat) chips.push({ label: 'Secretariat', cls: 'rc-sec' });
  if (roles?.isManteniment) chips.push({ label: 'Manteniment', cls: 'rc-man' });
  return chips;
}

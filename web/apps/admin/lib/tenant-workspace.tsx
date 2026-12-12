"use client";

// The tenant workspace on screen, for its pages: the tenant the workspace layout rendered (from `/me`), a client that
// sends its `X-Tenant-Id`, the actions the user holds there, and why the ones their roles allow can't be used now. The
// layout renders pages only once all of them are known. Below a resource that roles can be held at (a team's pages,
// S08 D20), its layout hands down the capabilities for that resource instead: the tenant-wide ones and those its
// roles there grant.
import { createContext, useContext, useMemo, type ReactNode } from "react";
import type { CapabilityAccess } from "./access";
import { tenantApi } from "./api";
import { unavailableReason, type UnavailableAction } from "./unavailable";
import type { MeTenant } from "./workspace";
import { useWorkspaceNavigation } from "./workspace-context";

export type TenantWorkspace = {
  tenant: MeTenant;
  client: ReturnType<typeof tenantApi>;
  /** Whether the user may perform the action here: on the resource on screen when its layout gave its capabilities. */
  can: (action: string) => boolean;
  /**
   * Whether the user may perform the action tenant-wide, whatever resource is on screen: for links that leave it (a
   * team manager can open their team but not the Teams directory).
   */
  canTenantWide: (action: string) => boolean;
  /**
   * Why an action the roles allow can't be used now ("Read-only: the subscription has ended"), or null. A control shows
   * when `can` or this says something: disabled, with the reason, in the second case (S04 D19).
   */
  unavailable: (action: string) => string | null;
};

type TenantContextValue = { tenant: MeTenant; unavailable: readonly UnavailableAction[]; access: CapabilityAccess };

// The layout hands its pages the tenant it rendered them for. A page that read `/me` itself could re-render with a
// newer `/me` before the layout does: after a member suspends or removes themselves the tenant is gone from it, and
// the page would fail where the layout is about to say "not found".
const TenantContext = createContext<TenantContextValue | null>(null);

export function TenantProvider({
  tenant,
  unavailable,
  access,
  children,
}: Readonly<TenantContextValue & { children: ReactNode }>) {
  const value = useMemo(() => ({ tenant, unavailable, access }), [tenant, unavailable, access]);
  return <TenantContext.Provider value={value}>{children}</TenantContext.Provider>;
}

/** What the user may do on one resource (`GET /me/capabilities` with its `scopeType` and `scopeId`). */
export type ScopedCapabilities = { actions: readonly string[]; unavailable: readonly UnavailableAction[] };

const ScopedCapabilitiesContext = createContext<ScopedCapabilities | null>(null);

/** Used by the layout of a resource's pages (a team's): its pages decide with these instead of the tenant-wide ones. */
export function ScopedCapabilitiesProvider({
  value,
  children,
}: Readonly<{ value: ScopedCapabilities; children: ReactNode }>) {
  return <ScopedCapabilitiesContext.Provider value={value}>{children}</ScopedCapabilitiesContext.Provider>;
}

export function useTenantWorkspace(): TenantWorkspace {
  const context = useContext(TenantContext);
  const scoped = useContext(ScopedCapabilitiesContext);
  const { actions } = useWorkspaceNavigation();
  if (!context) {
    throw new Error("useTenantWorkspace needs the tenant workspace layout.");
  }

  const { tenant, access } = context;
  const held = scoped?.actions ?? actions;
  const unavailable = scoped?.unavailable ?? context.unavailable;
  const tenantId = tenant.tenantId;
  const client = useMemo(() => tenantApi(tenantId), [tenantId]);
  return {
    tenant,
    client,
    can: (action) => held.includes(action),
    canTenantWide: (action) => actions.includes(action),
    unavailable: (action) => unavailableReason(action, unavailable, access),
  };
}

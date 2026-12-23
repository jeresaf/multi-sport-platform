"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { rolesAssignableAt } from "@msp/api-client/roles";
import { errorMessage } from "@msp/api-client/errors";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { useMutation } from "@tanstack/react-query";
import { useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { QuotaUsage } from "@/components/quota-usage";
import { call, isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { applyFieldErrors, invalidValueMessage, needsAlert } from "@/lib/form-errors";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { ownerRole, useRefreshMembership, useStaffUsage } from "./members-data";
import { roleScopes, sameScopedRole, ScopedRolesField } from "./scoped-roles-field";

const tenantRoles = rolesAssignableAt("TENANT");
const chooseARole = "Choose at least one role.";

const schema = z
  .object({
    email: z.email("Enter an email address, such as name@example.org."),
    roleCodes: z.array(z.string()),
    scopedRoles: z.array(
      z.object({
        roleCode: z.string(),
        scopeType: z.enum(roleScopes),
        scopeId: z.string(),
        name: z.string(),
      }),
    ),
  })
  // A team or competition role may come alone (S08 D14, S09 D24).
  .refine((values) => values.roleCodes.length > 0 || values.scopedRoles.length > 0, {
    message: chooseARole,
    path: ["roleCodes"],
  });
type Values = z.infer<typeof schema>;
const fields = { email: "email", roles: "roleCodes" } as const;

/** The request's roles: the tenant-wide ones first, then the roles at a team or a competition, in the order chosen. */
export function invitationRoles(values: Pick<Values, "roleCodes" | "scopedRoles">) {
  return [
    ...values.roleCodes.map((code) => ({ code, scopeType: "TENANT" as const })),
    ...values.scopedRoles.map((role) => ({ code: role.roleCode, scopeType: role.scopeType, scopeId: role.scopeId })),
  ];
}

/**
 * The server's refusals of single roles (`roles[i].code`, `roles[i].scopeId`): a tenant-wide one goes under the
 * roles, one at a team or a competition under that role (by its place among those roles).
 */
function roleFailures(error: unknown, tenantWideCount: number) {
  const scopedErrors: Record<number, string> = {};
  const shown: string[] = [];
  const tenantWideMessages = new Set<string>();
  for (const failure of isApiProblem(error) ? (error.problem.errors ?? []) : []) {
    const match = /^roles\[(\d+)\]\./.exec(failure.field);
    if (!match) {
      continue;
    }
    shown.push(failure.field);
    const index = Number(match[1]);
    const message = errorMessage(failure.code) ?? invalidValueMessage;
    if (index < tenantWideCount) {
      tenantWideMessages.add(message);
    } else {
      scopedErrors[index - tenantWideCount] = message;
    }
  }
  // Every distinct refusal of a tenant-wide role is said under those roles (PR 163, review R5).
  const tenantWide = tenantWideMessages.size > 0 ? [...tenantWideMessages].join(" ") : undefined;
  return { tenantWide, scopedErrors, shown };
}

/**
 * Invites a person by email with tenant-wide roles, roles at a team or a competition, or both (S08 D14, S09 D24); they get a link that lasts 7 days. Shows the staff users against
 * the plan (S04 D15); the server decides at the limit. The section disables its button once every seat is taken, so a
 * re-invitation to a pending address (which takes no new seat, D13) waits for a free seat too (tech debt, #73 R2).
 */
export function InviteDialog({
  isOwner,
  onOpenChange,
}: Readonly<{ isOwner: boolean; onOpenChange: (open: boolean) => void }>) {
  const { tenant, client } = useTenantWorkspace();
  const refresh = useRefreshMembership();
  const staffUsage = useStaffUsage(true);
  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: { email: "", roleCodes: [], scopedRoles: [] },
  });
  const [refused, setRefused] = useState<ReturnType<typeof roleFailures> | null>(null);

  const invite = useMutation({
    mutationFn: (values: Values) =>
      call(client.POST("/api/admin/v1/invitations", { body: { email: values.email, roles: invitationRoles(values) } })),
    onSuccess: async () => {
      await refresh();
      onOpenChange(false);
    },
    onError: (error, values) => {
      applyFieldErrors(error, fields, form.setError);
      const failures = roleFailures(error, values.roleCodes.length);
      setRefused(failures);
      if (failures.tenantWide) {
        form.setError("roleCodes", { type: "server", message: failures.tenantWide });
      }
      // Already a member: a fact about the address, so it goes under the address.
      if (isApiProblem(error, "AUTH_ALREADY_MEMBER")) {
        form.setError("email", { type: "server", message: errorMessage("AUTH_ALREADY_MEMBER") });
      }
      // Every seat taken meanwhile: the usage and the section's button catch up.
      if (isApiProblem(error, "ENTITLEMENT_QUOTA_EXCEEDED")) {
        void refresh();
      }
    },
  });

  const { errors } = form.formState;
  // The alert says only what no field shows: the roles' refusals are shown under them.
  const shownFields = { ...fields, ...Object.fromEntries((refused?.shown ?? []).map((field) => [field, field])) };
  const alert =
    invite.isError && !isApiProblem(invite.error, "AUTH_ALREADY_MEMBER") && needsAlert(invite.error, shownFields);

  return (
    <Dialog open onOpenChange={(open) => !invite.isPending && onOpenChange(open)}>
      <DialogContent className="max-h-[90vh] overflow-y-auto">
        <form className="grid gap-4" noValidate onSubmit={form.handleSubmit((values) => invite.mutate(values))}>
          <DialogHeader>
            <DialogTitle>Invite someone to {tenant.displayName}</DialogTitle>
            <DialogDescription>
              They get an email with a link that works for 7 days. A pending invitation to the same address is
              replaced.
            </DialogDescription>
          </DialogHeader>
          {staffUsage ? <QuotaUsage usage={staffUsage} unit="staff users" /> : null}
          {alert ? <ProblemAlert error={invite.error} /> : null}
          <FormField
            id="invite-email"
            label="Email"
            type="email"
            autoComplete="off"
            error={errors.email?.message}
            {...form.register("email")}
          />
          <Controller
            control={form.control}
            name="roleCodes"
            render={({ field }) => (
              <fieldset
                className="grid gap-1"
                aria-describedby={errors.roleCodes ? "invite-roles-error" : undefined}
                aria-invalid={errors.roleCodes ? true : undefined}
              >
                <legend className="mb-2 text-sm font-medium">Organisation-wide roles</legend>
                {tenantRoles
                  .filter((role) => isOwner || role.code !== ownerRole)
                  .map((role) => {
                    const id = `invite-role-${role.code}`;
                    return (
                      <div key={role.code} className="flex min-h-11 items-start gap-3 py-1">
                        <Checkbox
                          id={id}
                          className="mt-0.5"
                          checked={field.value.includes(role.code)}
                          onCheckedChange={(checked) =>
                            field.onChange(
                              checked === true
                                ? [...field.value, role.code]
                                : field.value.filter((code) => code !== role.code),
                            )
                          }
                          aria-describedby={`${id}-description`}
                        />
                        <div className="grid gap-0.5">
                          <Label htmlFor={id}>{humanizeCode(role.code)}</Label>
                          <p id={`${id}-description`} className="text-sm text-muted-foreground">
                            {role.description}
                          </p>
                        </div>
                      </div>
                    );
                  })}
                {errors.roleCodes ? (
                  <p id="invite-roles-error" className="text-sm text-destructive">
                    {errors.roleCodes.message}
                  </p>
                ) : null}
              </fieldset>
            )}
          />
          <Controller
            control={form.control}
            name="scopedRoles"
            render={({ field }) => (
              <>
                {roleScopes.map((scope) => (
                  <ScopedRolesField
                    key={scope}
                    scope={scope}
                    id={`invite-${scope.toLowerCase()}`}
                    value={field.value}
                    errorOf={(role) =>
                      refused?.scopedErrors[field.value.findIndex((chosen) => sameScopedRole(chosen, role))]
                    }
                    onAdd={(role) => {
                      setRefused(null);
                      form.clearErrors("roleCodes");
                      field.onChange([...field.value, role]);
                    }}
                    onRemove={(role) => {
                      // The places of the refusals shift once a role goes: they are dropped, the server says again.
                      setRefused(null);
                      field.onChange(field.value.filter((kept) => !sameScopedRole(kept, role)));
                    }}
                  />
                ))}
              </>
            )}
          />
          <DialogFooter>
            <Button variant="outline" disabled={invite.isPending} onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" disabled={invite.isPending}>
              {invite.isPending ? "Sending…" : "Send invitation"}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}

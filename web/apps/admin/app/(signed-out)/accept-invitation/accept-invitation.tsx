"use client";

import type { components } from "@msp/api-client";
import { Alert, AlertDescription, AlertTitle } from "@msp/ui/components/alert";
import { Button } from "@msp/ui/components/button";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { UserRound } from "lucide-react";
import Link from "next/link";
import { PageCard } from "@/components/page-card";
import { ProblemAlert } from "@/components/problem-alert";
import { SignInForm } from "@/components/sign-in-form";
import { meQueryKey, useMe, useSignOut } from "@/lib/account";
import { api, call, isApiProblem, isUnauthenticated } from "@/lib/api";
import { needsAlert } from "@/lib/form-errors";
import { humanizeCode } from "@/lib/codes";
import { useLinkToken } from "@/lib/link-token";
import { NewAccountForm } from "./new-account-form";

type Invitation = components["schemas"]["LookupInvitationResponse"];
type InvitedRole = components["schemas"]["LookupInvitationRoleResponse"];

// The new-account form shows these API fields under its inputs.
const newAccountFields = { password: "password" } as const;

const sameEmail = (a: string, b: string) => a.localeCompare(b, undefined, { sensitivity: "accent" }) === 0;

export function AcceptInvitation() {
  const link = useLinkToken();
  const token = link.ready ? link.token : null;

  const lookup = useQuery({
    queryKey: ["invitation", "lookup", token],
    queryFn: () => call(api.POST("/api/account/v1/invitations/lookup", { body: { token } })),
    enabled: token !== null,
  });
  const me = useMe();
  const signOut = useSignOut();
  const queryClient = useQueryClient();
  const accept = useMutation({
    mutationFn: (password?: string) =>
      call(api.POST("/api/account/v1/invitations/accept", { body: { token, password: password ?? null } })),
    // The organisation joined is among the user's from now on.
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: meQueryKey }),
  });

  if (!link.ready || (token && lookup.isPending)) {
    return <PageCard title="Invitation">Loading…</PageCard>;
  }

  if (!token) {
    return (
      <PageCard title="This link is incomplete">
        <p>Open the link from the invitation email again. If it still doesn&apos;t work, ask for a new invitation.</p>
      </PageCard>
    );
  }

  // Before the lookup's error: read again after accepting (a reconnect), the invitation is refused as already accepted.
  if (accept.isSuccess && lookup.data) {
    return <Accepted invitation={lookup.data} signedInAs={me.data?.email} />;
  }

  if (lookup.isError) {
    return (
      <PageCard title="Invitation">
        <ProblemAlert error={lookup.error} title="This invitation can't be used">
          {isApiProblem(lookup.error, "AUTH_INVITATION_ALREADY_ACCEPTED") ? <SignInLink /> : null}
        </ProblemAlert>
      </PageCard>
    );
  }

  const invitation = lookup.data!;
  const signedInAs = me.data?.email;
  const signedOut = me.isError && isUnauthenticated(me.error);

  const mismatch = signedInAs !== undefined && !sameEmail(signedInAs, invitation.email);

  return (
    <PageCard title={`Join ${invitation.tenantDisplayName}`} description={<InvitationSummary invitation={invitation} />}>
      {accept.isError && needsAlert(accept.error, invitation.accountExists ? {} : newAccountFields) ? (
        <ProblemAlert error={accept.error} />
      ) : null}
      {me.isError && !signedOut ? <ProblemAlert error={me.error} /> : null}
      {signOut.isError ? <ProblemAlert error={signOut.error} title="Couldn't sign you out" /> : null}

      {mismatch ? (
        <Alert>
          <UserRound aria-hidden="true" />
          <AlertTitle>You&apos;re signed in as {signedInAs}</AlertTitle>
          <AlertDescription>
            <p>
              This invitation is for <strong>{invitation.email}</strong>.{" "}
              {invitation.accountExists
                ? "Sign out, then sign in as that account to accept it."
                : "Accepting creates a new account for that address; you stay signed in as yourself. You can sign out first."}
            </p>
            <Button variant="outline" disabled={signOut.isPending} onClick={() => signOut.mutate()}>
              Sign out
            </Button>
          </AlertDescription>
        </Alert>
      ) : null}

      {invitation.accountExists ? (
        me.isPending ? null : signedOut ? (
          <>
            <p>
              <strong>{invitation.email}</strong> already has an account. Sign in to accept the invitation.
            </p>
            <SignInForm email={invitation.email} onSignedIn={() => undefined} />
          </>
        ) : mismatch ? null : (
          <Button disabled={accept.isPending} onClick={() => accept.mutate(undefined)}>
            {accept.isPending ? "Accepting…" : "Accept invitation"}
          </Button>
        )
      ) : (
        <NewAccountForm
          email={invitation.email}
          pending={accept.isPending}
          error={accept.error}
          onSubmit={(password) => accept.mutate(password)}
        />
      )}
    </PageCard>
  );
}

// A tenant-wide role by its name; a role at a team or a competition with the record named by the lookup, a team with
// its category so two teams of one club read apart (S08-T5d3): "Team manager for Kisaasi Kestrels FC Senior Men",
// "Competition manager for Metro League" (S09-T6e1).
function invitedRole(role: InvitedRole): string {
  const name = humanizeCode(role.code);
  if (role.scopeName) return `${name} for ${role.scopeName}`;
  if (role.scopeType === "TENANT") return name;
  return `${name} for a ${humanizeCode(role.scopeType).toLowerCase()} whose name isn't available`;
}

function InvitationSummary({ invitation }: Readonly<{ invitation: Invitation }>) {
  const roles = invitation.roles.map(invitedRole).join(", ");
  const expires = new Intl.DateTimeFormat("en-GB", { dateStyle: "long" }).format(new Date(invitation.expiresAt));
  return (
    <>
      You&apos;re invited as {roles}. The invitation is for {invitation.email} and works until {expires}.
    </>
  );
}

function Accepted({ invitation, signedInAs }: Readonly<{ invitation: Invitation; signedInAs?: string }>) {
  const signedInAsInvitee = signedInAs !== undefined && sameEmail(signedInAs, invitation.email);
  return (
    <PageCard title={`You've joined ${invitation.tenantDisplayName}`}>
      {signedInAsInvitee ? (
        <Button asChild>
          <Link href="/">Continue</Link>
        </Button>
      ) : (
        <>
          <p>
            Sign in as <strong>{invitation.email}</strong> to start.
            {signedInAs ? ` You're still signed in as ${signedInAs}: sign out first.` : ""}
          </p>
          <SignInLink />
        </>
      )}
    </PageCard>
  );
}

function SignInLink() {
  return (
    <Button asChild>
      <Link href="/sign-in">Sign in</Link>
    </Button>
  );
}

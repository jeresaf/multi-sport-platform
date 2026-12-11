"use client";

import { ArrowLeft } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ForbiddenView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { AddPersonFlow } from "./add-person-flow";

/** Registry → People → Add person (S06 D5, D6; admin-app.md): the steps of `AddPersonFlow`, then the person's page. */
export default function AddPersonPage() {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const router = useRouter();

  if (!can("person.create")) {
    const reason = unavailable("person.create");
    return reason ? (
      <section className="grid gap-4">
        <h1 className="text-2xl font-semibold">Add person</h1>
        <UnavailableNote id="add-person-unavailable" reason={reason} />
      </section>
    ) : (
      <ForbiddenView />
    );
  }

  const peopleHref = `${tenantPath(tenant.slug)}/people`;
  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <Link
        href={peopleHref}
        className="flex items-center gap-1 justify-self-start text-sm text-primary underline-offset-4 hover:underline"
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        People
      </Link>
      <AddPersonFlow title="Add person" onCreated={(person) => router.push(`${peopleHref}/${person.id}`)} />
    </section>
  );
}

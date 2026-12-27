"use client";

import { Button } from "@msp/ui/components/button";
import { Input } from "@msp/ui/components/input";
import { Label } from "@msp/ui/components/label";
import { Plus } from "lucide-react";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { EmptyState } from "@/components/empty-state";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { SelectField } from "@/components/select-field";
import { StatusBadge } from "@/components/status-badge";
import { ForbiddenView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, wide } from "@/components/viewer/facts";
import { actionAccess } from "@/lib/action-access";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportVariants } from "../sports/sports-data";
import {
  competitionFilters,
  competitionStatuses,
  newCompetitionActions,
  useCompetitions,
  type CompetitionFilters,
  type CompetitionListItem,
} from "./competitions-data";
import { quickMatchActions } from "./quick-match-data";
import { QuickMatchButton } from "./quick-match-dialog";

const unavailableId = "new-competition-unavailable";
/** How long the search waits after the last key before it asks. */
const searchDelay = 300;
const linkClass = "break-words text-primary underline-offset-4 hover:underline";

/** A competition's current edition: its label and status, or that it has none yet. */
function CurrentEdition({ edition }: Readonly<{ edition: CompetitionListItem["currentEdition"] }>) {
  if (edition === null) {
    return <span className="text-muted-foreground">No edition yet</span>;
  }
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <span>{edition.label}</span>
      <StatusBadge status={edition.status} />
    </span>
  );
}

/**
 * Competitions (S09 D21): the tenant's competitions sorted by name, each with its sport (named from its definition,
 * AR-29), its current edition and that edition's status, and its own status. Searched by name and filtered by sport and
 * status; the search and filters are in the address, so going back from a competition keeps them. **New competition**
 * opens the wizard; **Quick match** (S10 D20) is one contest in a dialog.
 */
export default function CompetitionsPage() {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const add = actionAccess(newCompetitionActions, can, unavailable);
  const quick = actionAccess(quickMatchActions, can, unavailable);
  // A read-only tenant's reason is the same for both: said once.
  const reason = add.reason ?? quick.reason;
  const searchParams = useSearchParams();
  const pathname = usePathname();
  const router = useRouter();
  const filters = useMemo(() => competitionFilters(new URLSearchParams(searchParams.toString())), [searchParams]);
  const competitions = useCompetitions(filters);
  const sports = useSportVariants();
  const [typed, setTyped] = useState(filters.q ?? "");
  // The text the page last put in the address: different text came from elsewhere (the navigation's entry, going
  // back), so the box shows it rather than writing its own back.
  const written = useRef(filters.q ?? "");

  const change = (next: CompetitionFilters) => {
    const merged = { ...filters, ...next };
    written.current = merged.q ?? "";
    const params = new URLSearchParams();
    for (const [key, value] of Object.entries(merged)) {
      if (value) {
        params.set(key, value);
      }
    }
    const query = params.toString();
    router.replace(query ? `${pathname}?${query}` : pathname, { scroll: false });
  };

  useEffect(() => {
    const fromAddress = filters.q ?? "";
    if (fromAddress !== written.current) {
      written.current = fromAddress;
      setTyped(fromAddress);
    }
  }, [filters.q]);

  // The text follows the typing once it pauses; the selects change at once.
  const q = typed.trim();
  useEffect(() => {
    if (q === (filters.q ?? "")) {
      return;
    }
    const timer = setTimeout(() => change({ q: q || undefined }), searchDelay);
    return () => clearTimeout(timer);
    // `change` is rebuilt each render from these same filters.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [q, filters]);

  if (!can("competition.read")) {
    return <ForbiddenView />;
  }

  const root = tenantPath(tenant.slug);
  const variants = sports.data?.items ?? [];
  const sportName = (code: string) => variants.find((variant) => variant.variant === code)?.name ?? humanizeCode(code);
  const items = competitions.data?.pages.flatMap((page) => page.items) ?? [];
  const filtered = Object.values(filters).some(Boolean);

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div className="grid gap-1">
          <h1 className="text-2xl font-semibold">Competitions</h1>
          <p className="text-muted-foreground">
            The leagues, cups and tournaments your organisation runs, each with its editions.
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          {quick.allowed || quick.reason ? <QuickMatchButton disabledBy={quick.allowed ? null : unavailableId} /> : null}
          {add.allowed ? (
            <Button asChild>
              <Link href={`${root}/competitions/new`}>
                <Plus aria-hidden="true" />
                New competition
              </Link>
            </Button>
          ) : add.reason ? (
            <Button disabled aria-describedby={unavailableId}>
              <Plus aria-hidden="true" />
              New competition
            </Button>
          ) : null}
        </div>
      </header>
      {reason ? <UnavailableNote id={unavailableId} reason={reason} /> : null}

      <form
        role="search"
        aria-label="Competitions"
        className="grid gap-4 tablet:grid-cols-2 desktop:grid-cols-3"
        onSubmit={(event) => {
          event.preventDefault();
          change({ q: q || undefined });
        }}
      >
        <div className="grid gap-2 tablet:col-span-2 desktop:col-span-1">
          <Label htmlFor="competitions-search">Search</Label>
          <Input
            id="competitions-search"
            type="search"
            value={typed}
            onChange={(event) => setTyped(event.target.value)}
            placeholder="Name"
            autoComplete="off"
          />
        </div>
        {variants.length > 0 || filters.variant ? (
          <SelectField
            id="competitions-variant"
            label="Sport"
            value={filters.variant ?? ""}
            onChange={(event) => change({ variant: event.target.value || undefined })}
          >
            <option value="">Any sport</option>
            {variants.map((variant) => (
              <option key={variant.variant} value={variant.variant}>
                {variant.name}
              </option>
            ))}
            {filters.variant && !variants.some((variant) => variant.variant === filters.variant) ? (
              <option value={filters.variant}>{humanizeCode(filters.variant)}</option>
            ) : null}
          </SelectField>
        ) : null}
        <SelectField
          id="competitions-status"
          label="Status"
          value={filters.status ?? ""}
          onChange={(event) => change({ status: (event.target.value || undefined) as CompetitionFilters["status"] })}
        >
          <option value="">All but archived</option>
          {competitionStatuses.map((status) => (
            <option key={status} value={status}>
              {humanizeCode(status)}
            </option>
          ))}
        </SelectField>
      </form>

      {competitions.isPending ? <Loading /> : null}
      {competitions.isError ? <ProblemAlert error={competitions.error} /> : null}
      {competitions.isSuccess && items.length === 0 ? (
        filtered ? (
          <EmptyState title="No competition matches">Try another spelling or fewer filters.</EmptyState>
        ) : (
          <EmptyState title="No competitions yet">The competitions your organisation runs are listed here.</EmptyState>
        )
      ) : null}
      {items.length > 0 ? (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead className={wide}>Sport</TableHead>
              <TableHead className={wide}>Current edition</TableHead>
              <TableHead className={wide}>Status</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((competition) => {
              const sport = sportName(competition.variant);
              const edition: ReactNode = <CurrentEdition edition={competition.currentEdition} />;
              return (
                <TableRow key={competition.id}>
                  <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                    <RowName
                      name={
                        <span className="grid">
                          <Link href={`${root}/competitions/${competition.id}`} className={linkClass}>
                            {competition.name}
                          </Link>
                          {competition.shortName ? (
                            <span className="text-sm font-normal text-muted-foreground">{competition.shortName}</span>
                          ) : null}
                        </span>
                      }
                      details={[
                        ["Sport", sport],
                        ["Current edition", edition],
                        ["Status", humanizeCode(competition.status)],
                      ]}
                    />
                  </TableHead>
                  <TableCell className={wide}>{sport}</TableCell>
                  <TableCell className={`${wide} whitespace-normal`}>{edition}</TableCell>
                  <TableCell className={wide}>
                    <StatusBadge status={competition.status} />
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      ) : null}
      {competitions.hasNextPage ? (
        <Button
          variant="outline"
          className="justify-self-start"
          disabled={competitions.isFetchingNextPage}
          onClick={() => void competitions.fetchNextPage()}
        >
          {competitions.isFetchingNextPage ? "Loading…" : "Show more"}
        </Button>
      ) : null}
    </section>
  );
}

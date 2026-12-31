"use client";

import { ProblemAlert } from "@/components/problem-alert";
import { isUnauthenticated } from "@/lib/api";

type Read = Readonly<{ data: unknown; error: unknown }>;

/** The first of a page's reads that failed with nothing read before: only then does the failure take the page's place. */
export const unread = (reads: readonly Read[]) => reads.find((read) => read.error && read.data === undefined) ?? null;

/**
 * A page's data is read again behind it (the connection comes back, a change is saved). When that fails, the page stays, with
 * what was read before and what is being typed, and this says so above it. A 401 is the guard's: the user signs in.
 */
export function RefreshAlert({ reads }: Readonly<{ reads: readonly Read[] }>) {
  const failed = reads.find((read) => read.error && read.data !== undefined && !isUnauthenticated(read.error));
  return failed ? <ProblemAlert error={failed.error} title="This page may be out of date" /> : null;
}

import type { ReactNode } from "react";

type StatusPageProps = {
  title: string;
  children: ReactNode;
  /** Shown so a fan can quote it when reporting a problem (the Next.js error digest, also in the server log). */
  reference?: string;
  /** Inside the site's header and footer: fills the space between them instead of the whole screen. */
  framed?: boolean;
};

/** A message in place of a page: unknown host or page, unavailable tenant, error. */
export function StatusPage({ title, children, reference, framed = false }: StatusPageProps) {
  return (
    <main
      className={`mx-auto flex max-w-xl flex-col items-center justify-center gap-4 px-4 text-center ${framed ? "flex-1 py-16" : "min-h-screen"}`}
    >
      <h1 className="text-2xl font-semibold tablet:text-3xl">{title}</h1>
      <div className="text-text-muted">{children}</div>
      {reference ? (
        <p className="text-sm text-text-muted">
          Reference: <code>{reference}</code>
        </p>
      ) : null}
    </main>
  );
}

import Link from "next/link";
import type { ReactNode } from "react";
import type { Site } from "@/lib/site";

const links = [
  { href: "/", name: "Home" },
  { href: "/competitions", name: "Competitions" },
];

/** The frame of every tenant page: the tenant's name on top, the footer below. Branding arrives with S22. */
export function SiteShell({ site, children }: { site: Site; children: ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col">
      <header className="border-b border-border bg-surface">
        <div className="mx-auto flex min-h-14 max-w-6xl flex-wrap items-center justify-between gap-x-6 px-4 desktop:px-6">
          <Link href="/" className="inline-flex min-h-11 items-center text-lg font-semibold">
            {site.displayName}
          </Link>
          <nav aria-label="Main">
            <ul className="flex gap-4">
              {links.map(({ href, name }) => (
                <li key={href}>
                  <Link href={href} className="inline-flex min-h-11 items-center text-sm font-medium underline-offset-4 hover:underline">
                    {name}
                  </Link>
                </li>
              ))}
            </ul>
          </nav>
        </div>
      </header>
      <div className="flex flex-1 flex-col">{children}</div>
      <footer className="border-t border-border bg-surface">
        <p className="mx-auto max-w-6xl px-4 py-6 text-sm text-text-muted desktop:px-6">
          {site.displayName} · Runs on MSP
        </p>
      </footer>
    </div>
  );
}

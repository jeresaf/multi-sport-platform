import type { Metadata } from "next";
import Link from "next/link";
import { SiteShell } from "@/components/site-shell";
import { StatusPage } from "@/components/status-page";
import { getCurrentSite } from "@/lib/current-site";

const title = "Page not found";

export async function generateMetadata(): Promise<Metadata> {
  const result = await getCurrentSite();
  // Absolute: a page of the site that calls notFound() would add the site's name again.
  return { title: { absolute: result.kind === "found" ? `${title} · ${result.site.displayName}` : title }, robots: { index: false } };
}

// An unknown page of a known site, inside the site's frame with a way back; or an unknown host, which has no site to show.
export default async function NotFound() {
  const result = await getCurrentSite();
  if (result.kind !== "found") {
    return (
      <StatusPage title="We can't find this page">
        <p>Check the address and try again.</p>
      </StatusPage>
    );
  }

  return (
    <SiteShell site={result.site}>
      <StatusPage title="We can't find this page" framed>
        <p>Check the address, or start from the home page.</p>
        <Link href="/" className="mt-2 inline-flex min-h-11 items-center font-medium text-primary underline underline-offset-4">
          Go to the home page
        </Link>
      </StatusPage>
    </SiteShell>
  );
}

import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { getCurrentSite } from "@/lib/current-site";

// Any address no other page answers. Without this page Next.js shows the root not-found page, outside the site's frame.
export async function generateMetadata(): Promise<Metadata> {
  const result = await getCurrentSite();
  // For an unavailable or unknown site the layout's own title stands.
  return result.kind === "found" ? { title: "Page not found", robots: { index: false } } : {};
}

export default function UnknownPage() {
  return notFound();
}

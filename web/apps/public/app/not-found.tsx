import type { Metadata } from "next";
import { StatusPage } from "@/components/status-page";

export const metadata: Metadata = { title: "Page not found", robots: { index: false } };

// Unknown host: no tenant serves it. An unknown page of a known site is (site)/not-found.tsx.
export default function NotFound() {
  return (
    <StatusPage title="We can't find this page">
      <p>Check the address and try again.</p>
    </StatusPage>
  );
}

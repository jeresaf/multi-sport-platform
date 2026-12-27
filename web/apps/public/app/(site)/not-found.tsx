import Link from "next/link";
import { StatusPage } from "@/components/status-page";

// An unknown page of a known site: inside the site's frame, with a way back.
export default function SiteNotFound() {
  return (
    <StatusPage title="We can't find this page" framed>
      <p>Check the address, or start from the home page.</p>
      <Link href="/" className="mt-2 inline-flex min-h-11 items-center font-medium text-primary underline underline-offset-4">
        Go to the home page
      </Link>
    </StatusPage>
  );
}

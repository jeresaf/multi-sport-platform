import { headers } from "next/headers";
import { cache } from "react";
import { apiClient } from "./api";
import { fetchSite, type SiteResult } from "./site";

/**
 * The site for the current request, looked up once per render (metadata, layout and page share it).
 * The incoming `Host` is forwarded as is: public data is public (D7). Behind a production proxy this must read the
 * proxy's forwarded host instead (PROGRESS.md follow-up).
 */
export const getCurrentSite = cache(async (): Promise<SiteResult> => {
  const requestHeaders = await headers();
  return fetchSite(apiClient(), requestHeaders.get("host"));
});

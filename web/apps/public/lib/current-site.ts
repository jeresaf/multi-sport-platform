import { headers } from "next/headers";
import { cache } from "react";
import { apiClient, requestHost } from "./api";
import { fetchSite, type SiteResult } from "./site";

/** The site for the current request, looked up once per render (metadata, layout and page share it). */
export const getCurrentSite = cache(async (): Promise<SiteResult> => fetchSite(apiClient(), requestHost(await headers())));

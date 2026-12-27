import { headers } from "next/headers";
import { cache } from "react";
import { apiClient, requestHost } from "./api";
import { fetchSite, hostName, type SiteResult } from "./site";

/** The site for the current request, looked up once per render (metadata, layout and page share it). */
export const getCurrentSite = cache(async (): Promise<SiteResult> => fetchSite(apiClient(), requestHost(await headers())));

/** The host every read of the site's data sends. */
export const getSiteHost = async (): Promise<string> => hostName(requestHost(await headers())) ?? "";

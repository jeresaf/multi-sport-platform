// The API as the Next.js server sees it. Server-side only: the browser never calls the API's address.
import { createApiClient, type ApiClient } from "@msp/api-client";

export const apiTimeoutMs = 5_000;

/**
 * The host the visitor asked for, as received: public data is public (D7). Behind a production proxy this must read the
 * proxy's forwarded host instead (PROGRESS.md follow-up).
 */
export function requestHost(headers: Pick<Headers, "get">): string | null {
  return headers.get("host");
}

export function apiClient(): ApiClient {
  return createApiClient({ baseUrl: process.env.MSP_API_URL || "http://localhost:5080" });
}

// The API as the Next.js server sees it. Server-side only: the browser never calls the API's address.
import { createApiClient, isProblemDetails, type ApiClient } from "@msp/api-client";

const apiTimeoutMs = 5_000;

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

/**
 * What every public read sends: the site's host, which tells the API the tenant. Responses differ per host and the API
 * caches its lookups, so the app keeps no copy.
 */
export function publicRequest(host: string) {
  return {
    headers: { "X-Forwarded-Host": host },
    cache: "no-store" as const,
    signal: AbortSignal.timeout(apiTimeoutMs),
  };
}

/** The error of a read the API refused or failed, with what support needs to find it in the API's log. */
export function readFailure(what: string, response: Response, error: unknown): Error {
  const correlationId = isProblemDetails(error) ? error.correlationId : undefined;
  return new Error(`The ${what} lookup failed (API status ${response.status}, correlation ID: ${correlationId ?? "none"}).`);
}

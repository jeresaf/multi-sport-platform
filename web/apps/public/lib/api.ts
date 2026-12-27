// The API as the Next.js server sees it. Server-side only: the browser never calls the API's address.
import { createApiClient, type ApiClient } from "@msp/api-client";

export const apiTimeoutMs = 5_000;

export function apiClient(): ApiClient {
  return createApiClient({ baseUrl: process.env.MSP_API_URL || "http://localhost:5080" });
}

// Logos and badges on the site's own address. Public reads link them as `/api/public/v1/assets/{id}/{variant}`, relative to
// the API's origin, and the API needs the site's host to know the tenant: this app forwards both.
import type { ApiClient } from "@msp/api-client";
import { apiTimeoutMs } from "./api";
import { hostName } from "./site";

const variants = ["thumbnail", "medium"] as const;
const uuid = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/** An answer without an image. Never cached, so an image that comes back isn't missing for a day. */
const refusal = (status: number) => new Response(null, { status, headers: { "Cache-Control": "no-store" } });

export async function fetchAsset(
  client: ApiClient,
  hostHeader: string | null | undefined,
  assetId: string,
  variantSegment: string,
): Promise<Response> {
  const host = hostName(hostHeader);
  const variant = variants.find((known) => known === variantSegment);
  if (!host || !variant || !uuid.test(assetId)) {
    return refusal(404);
  }

  try {
    const { data, response } = await client.GET("/api/public/v1/assets/{assetId}/{variant}", {
      params: { path: { assetId, variant } },
      headers: { "X-Forwarded-Host": host },
      cache: "no-store",
      signal: AbortSignal.timeout(apiTimeoutMs),
      // Read whole: at most 640 px, and a slow phone then can't hold the API's connection past the timeout.
      parseAs: "arrayBuffer",
    });
    if (!data) {
      return refusal(response.status === 404 || response.status === 403 ? response.status : 502);
    }

    return new Response(data, {
      headers: {
        "Content-Type": response.headers.get("Content-Type") ?? "image/webp",
        "Cache-Control": response.headers.get("Cache-Control") ?? "no-store",
        "X-Content-Type-Options": "nosniff",
      },
    });
  } catch {
    return refusal(502);
  }
}

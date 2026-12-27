import { createApiClient } from "@msp/api-client";
import { describe, expect, it } from "vitest";
import { fetchAsset } from "./asset";

const assetId = "0192a1b2-0000-7000-8000-00000000a101";
const image = new Uint8Array([82, 73, 70, 70]);

function clientAnswering(respond: () => Response) {
  const requests: Request[] = [];
  const client = createApiClient({
    baseUrl: "http://localhost:5080",
    fetch: async (request: Request) => {
      requests.push(request);
      return respond();
    },
  });
  return { client, requests };
}

const webp = () =>
  new Response(image, { headers: { "Content-Type": "image/webp", "Cache-Control": "public, max-age=86400", "X-Correlation-Id": "kmsa.1" } });

const problem = (status: number) =>
  new Response(JSON.stringify({ status, code: "MEDIA_NOT_FOUND" }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

describe("fetchAsset", () => {
  it("asks the API with the site's host and answers with the image and its caching", async () => {
    const { client, requests } = clientAnswering(webp);

    const response = await fetchAsset(client, "KMSA.localhost:3000", assetId, "medium");

    expect(requests.map((request) => request.url)).toEqual([`http://localhost:5080/api/public/v1/assets/${assetId}/medium`]);
    expect(requests[0]!.headers.get("X-Forwarded-Host")).toBe("kmsa.localhost");
    expect(response.status).toBe(200);
    expect(new Uint8Array(await response.arrayBuffer())).toEqual(image);
    expect(Object.fromEntries(response.headers)).toEqual({
      "content-type": "image/webp",
      "cache-control": "public, max-age=86400",
      "x-content-type-options": "nosniff",
    });
  });

  it.each([
    ["no host", null, assetId, "medium"],
    ["another variant", "kmsa.localhost", assetId, "original"],
    ["an ID that isn't one", "kmsa.localhost", "..", "medium"],
  ])("is not found without asking the API for %s", async (_, host, id, variant) => {
    const { client, requests } = clientAnswering(webp);

    const response = await fetchAsset(client, host, id, variant);

    expect(response.status).toBe(404);
    expect(requests).toHaveLength(0);
  });

  it.each([
    [404, 404],
    [403, 403],
    [500, 502],
  ])("turns the API's %i into %i, never cached and without a body", async (status, expected) => {
    const { client } = clientAnswering(() => problem(status));

    const response = await fetchAsset(client, "kmsa.localhost", assetId, "thumbnail");

    expect(response.status).toBe(expected);
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    expect(await response.text()).toBe("");
  });

  it("is a bad gateway when the API can't be reached", async () => {
    const { client } = clientAnswering(() => {
      throw new TypeError("fetch failed");
    });

    expect((await fetchAsset(client, "kmsa.localhost", assetId, "medium")).status).toBe(502);
  });
});

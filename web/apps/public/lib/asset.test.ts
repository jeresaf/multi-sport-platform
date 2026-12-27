import { createApiClient } from "@msp/api-client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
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
  new Response(JSON.stringify({ type: "about:blank", title: "Refused", status, code: "MEDIA_NOT_FOUND", correlationId: "kmsa.7" }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

describe("fetchAsset", () => {
  const log = vi.spyOn(console, "error");
  beforeEach(() => void log.mockImplementation(() => {}));
  afterEach(() => void log.mockReset());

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
    [404, 404, 0],
    [403, 403, 0],
    [500, 502, 1],
  ])("turns the API's %i into %i, never cached and without a body, and logs %i failures", async (status, expected, logged) => {
    const { client } = clientAnswering(() => problem(status));

    const response = await fetchAsset(client, "kmsa.localhost", assetId, "thumbnail");

    expect(response.status).toBe(expected);
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    expect(await response.text()).toBe("");
    expect(log).toHaveBeenCalledTimes(logged);
    if (logged) {
      expect(log).toHaveBeenCalledWith(expect.stringContaining("API status 500, correlation ID: kmsa.7"));
    }
  });

  it("is a bad gateway when the API can't be reached", async () => {
    const { client } = clientAnswering(() => {
      throw new TypeError("fetch failed");
    });

    expect((await fetchAsset(client, "kmsa.localhost", assetId, "medium")).status).toBe(502);
    expect(log).toHaveBeenCalledWith(expect.stringContaining("no API response: fetch failed"));
  });
});

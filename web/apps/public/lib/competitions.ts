// The competitions the site shows and their public editions (S10 D21, D24).
import type { ApiClient, components } from "@msp/api-client";
import { publicRequest, readFailure } from "./api";

type Schemas = components["schemas"];
export type Competition = Schemas["PublicCompetitionResponse"];
export type CompetitionItem = Schemas["PublicCompetitionListItem"];
export type Edition = Schemas["PublicEditionResponse"];

export const competitionHref = (slug: string, editionSlug?: string) =>
  `/competitions/${encodeURIComponent(slug)}${editionSlug === undefined ? "" : `?edition=${encodeURIComponent(editionSlug)}`}`;

const listLimit = 100;

/** A page of the competitions by name; a cursor the API doesn't know starts from the first. */
export async function fetchCompetitions(
  client: ApiClient,
  host: string,
  cursor: string | null,
): Promise<{ competitions: CompetitionItem[]; nextCursor: string | null }> {
  const { data, error, response } = await client.GET("/api/public/v1/competitions", {
    ...publicRequest(host),
    params: { query: { limit: listLimit, ...(cursor === null ? {} : { cursor }) } },
  });
  if (data) return { competitions: data.items, nextCursor: data.page.nextCursor };
  if (response.status === 400 && cursor !== null) return fetchCompetitions(client, host, null);
  throw readFailure("competitions", response, error);
}

/** A competition with its public editions, or null when the site has none at this address. */
export async function fetchCompetition(client: ApiClient, host: string, slug: string): Promise<Competition | null> {
  const { data, error, response } = await client.GET("/api/public/v1/competitions/{idOrSlug}", {
    ...publicRequest(host),
    params: { path: { idOrSlug: slug } },
  });
  if (data) return data;
  if (response.status === 404) return null;
  throw readFailure("competition", response, error);
}

/**
 * The edition a competition opens with (owner, S10-T7): the one running today, else the next to start, else the latest.
 * A cancelled one only opens when chosen, so null when all are. `editions` come latest start first, as the API gives them.
 */
export function openingEdition(editions: readonly Edition[], today: string): Edition | null {
  const standing = editions.filter((edition) => edition.status !== "CANCELLED");
  return (
    standing.find((edition) => edition.startDate <= today && today <= edition.endDate) ??
    standing.filter((edition) => edition.startDate > today).at(-1) ??
    standing[0] ??
    null
  );
}

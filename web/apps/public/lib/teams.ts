// A team as the site shows it (S07 D13, S10 D24).
import type { ApiClient, components } from "@msp/api-client";
import { publicRequest, readFailure } from "./api";

export type Team = components["schemas"]["PublicTeamResponse"];

export const teamHref = (slug: string) => `/teams/${encodeURIComponent(slug)}`;

/** A team, or null when the site has none at this address. */
export async function fetchTeam(client: ApiClient, host: string, slug: string): Promise<Team | null> {
  const { data, error, response } = await client.GET("/api/public/v1/teams/{idOrSlug}", {
    ...publicRequest(host),
    params: { path: { idOrSlug: slug } },
  });
  if (data) return data;
  if (response.status === 404) return null;
  throw readFailure("team", response, error);
}

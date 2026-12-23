// A competition's details (S09 D2): the fields New competition's Basics and Edit details ask, their checks, and the
// requests Edit details sends. The sport and the slug aren't here: neither changes once the competition exists.
import type { components } from "@msp/api-client";
import { z } from "zod";
import type { ApiFields } from "@/lib/form-errors";
import type { Competition } from "./competitions-data";

export type UpdateCompetitionRequest = components["schemas"]["UpdateCompetitionRequest"];

/** The competition's and the edition's limits (S09 D2, D3), as the API checks them. */
export const limits = { name: 100, shortName: 30, description: 1000, label: 50 } as const;

export type CompetitionDetails = {
  name: string;
  shortName: string;
  governingOrganisationId: string;
  /** The organisation chosen, named on the form and on Review (not sent). */
  governingOrganisationName: string;
  description: string;
};

export const text = (max: number, label: string) =>
  z.string().refine((value) => value.trim().length <= max, `Keep ${label} to ${max} characters.`);

export const required = (max: number, label: string, missing: string) =>
  text(max, label).refine((value) => value.trim().length > 0, missing);

/** The details' checks; the API checks them again, and the name against the sport's other competitions. */
export const competitionDetailsShape = {
  name: required(limits.name, "the name", "Enter the competition's name."),
  shortName: text(limits.shortName, "the short name"),
  governingOrganisationId: z.string(),
  governingOrganisationName: z.string(),
  description: text(limits.description, "the description"),
};

export const competitionDetailsSchema = z.object(competitionDetailsShape);

/** The details' fields by the API's names, for a refusal's failures. */
export const competitionDetailFields: ApiFields<CompetitionDetails> = {
  name: "name",
  shortName: "shortName",
  governingOrganisationId: "governingOrganisationId",
  description: "description",
};

/** The form's values from the competition as it is. */
export function fromCompetition(competition: Competition): CompetitionDetails {
  return {
    name: competition.name,
    shortName: competition.shortName ?? "",
    governingOrganisationId: competition.governingOrganisation?.id ?? "",
    governingOrganisationName: competition.governingOrganisation?.displayName ?? "",
    description: competition.description ?? "",
  };
}

export const optional = (value: string) => value.trim() || null;

/** Edit details' `PUT`: every detail, replaced (an empty optional one is cleared). */
export function toUpdateCompetition(values: CompetitionDetails): UpdateCompetitionRequest {
  return {
    name: values.name.trim(),
    shortName: optional(values.shortName),
    governingOrganisationId: values.governingOrganisationId || null,
    description: optional(values.description),
  };
}

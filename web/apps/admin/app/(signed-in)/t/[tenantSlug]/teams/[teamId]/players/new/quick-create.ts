// Quick-create (S08 D19): what Add player needs to add someone who isn't in the registry yet.
import type { Person } from "../../../../people/people-data";
import type { PlayerChoice } from "../../../players-data";

/** The actions quick-create (D19) needs beside Add player's: the person, then their athlete profile. */
export const quickCreateActions: readonly string[] = ["person.create", "athlete_profile.create"];

/** The person quick-created, as the candidate search would list them: no open membership yet (D19). */
export function choiceOf(person: Person, variant: string): PlayerChoice {
  // An archived profile isn't one (S06 T4a): a new person has only the one just added.
  const profile = person.athleteProfiles.find((item) => item.variant === variant);
  const profileStatus = profile && profile.status !== "ARCHIVED" ? profile.status : null;
  return {
    id: person.id,
    status: person.status,
    person: {
      id: person.id,
      displayName: person.displayName,
      birthYear: person.birthYear,
      ageStatus: person.ageStatus,
      status: person.status,
      profileStatus,
      primaryPosition: profile?.primaryPosition ?? null,
    },
    current: [],
  };
}

import { useEffect, useState } from "react";
import type { FieldValues, UseFormReturn } from "react-hook-form";

/**
 * The settings a form started from. Read again behind the form, they replace it only while nothing is changed in it: a change
 * being made stays, and is saved from the version it started from, so that someone else's change since is reported as a
 * conflict, not overwritten unseen.
 */
export function useSettingsBasis<Settings, Values extends FieldValues>(
  read: Settings,
  form: UseFormReturn<Values>,
  toValues: (settings: Settings) => Values,
) {
  const [basis, setBasis] = useState(read);
  const { reset } = form;
  const { isDirty } = form.formState;
  const start = (settings: Settings) => {
    setBasis(settings);
    reset(toValues(settings));
  };
  useEffect(() => {
    if (read !== basis && !isDirty) {
      // eslint-disable-next-line react-hooks/set-state-in-effect -- the form's own state (reset) changes with it
      setBasis(read);
      reset(toValues(read));
    }
  }, [read, basis, isDirty, reset, toValues]);
  return {
    basis,
    /** After a save: the form starts from what was saved. */
    start,
    /** After a conflict: what was typed is given up, and the form takes what is read next (or was read already). */
    giveUp: () => reset(toValues(basis)),
  };
}

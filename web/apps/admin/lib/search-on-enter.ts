import type { KeyboardEvent } from "react";

/**
 * For a search box inside another form: Enter searches now instead of sending the form, which would save the record without
 * the choice being searched for. Enter that ends an input method's composition does neither.
 */
export const searchOnEnter = (search: (text: string) => void) => (event: KeyboardEvent<HTMLInputElement>) => {
  if (event.key !== "Enter" || event.nativeEvent.isComposing) return;
  event.preventDefault();
  search(event.currentTarget.value.trim());
};

import { fireEvent } from "@testing-library/react";

/** Enter in a text field as a browser does it: unless the key is handled, it presses the form's submit button. jsdom doesn't. */
export function pressEnter(input: HTMLElement) {
  const unhandled = fireEvent.keyDown(input, { key: "Enter", code: "Enter" });
  const submit = (input as HTMLInputElement).form?.querySelector<HTMLButtonElement>("button[type=submit]");
  if (unhandled && submit && !submit.matches(":disabled")) fireEvent.click(submit);
}

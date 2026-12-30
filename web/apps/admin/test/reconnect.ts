import { onlineManager } from "@tanstack/react-query";
import { act } from "@testing-library/react";

/** The browser loses its connection and gets it back: TanStack Query reads the mounted queries again. */
export async function reconnect() {
  await act(async () => {
    onlineManager.setOnline(false);
    onlineManager.setOnline(true);
    await new Promise((resolve) => setTimeout(resolve, 50));
  });
}

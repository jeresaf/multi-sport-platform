// `ActionDialog` and `CommandDialog` opened from a plain button (no `DialogTrigger`): closing with Cancel or Escape
// gives the focus back to that button, not the page's body (S07-T6b-1 re-review N1, carried over to S08-T5a). A
// caller's own `onCloseAutoFocus` that moves the focus elsewhere still wins.
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it } from "vitest";
import { ActionDialog } from "./action-dialog";
import { CommandDialog } from "./command-dialog";

afterEach(cleanup);

function OpenedAction({ elsewhere = false }: Readonly<{ elsewhere?: boolean }>) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        Suspend
      </button>
      <h2 id="elsewhere" tabIndex={-1}>
        Players
      </h2>
      <ActionDialog
        open={open}
        onOpenChange={setOpen}
        title="Suspend"
        description="Suspends the membership."
        confirmLabel="Suspend"
        pending={false}
        error={null}
        onConfirm={() => setOpen(false)}
        onReload={() => setOpen(false)}
        onCloseAutoFocus={
          elsewhere
            ? (event) => {
                event.preventDefault();
                document.getElementById("elsewhere")?.focus();
              }
            : undefined
        }
      />
    </>
  );
}

function OpenedCommand() {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        End membership
      </button>
      {open ? (
        <CommandDialog
          title="End membership"
          description="Ends the membership."
          submitLabel="End membership"
          pending={false}
          error={null}
          showAlert={false}
          onSubmit={() => setOpen(false)}
          onOpenChange={setOpen}
        >
          <p>Fields</p>
        </CommandDialog>
      ) : null}
    </>
  );
}

async function openFrom(name: string) {
  const opener = screen.getByRole("button", { name });
  opener.focus();
  fireEvent.click(opener);
  await screen.findByRole("dialog");
  return opener;
}

describe("dialogs opened from a plain button", () => {
  it("ActionDialog gives the focus back after Cancel", async () => {
    render(<OpenedAction />);
    const opener = await openFrom("Suspend");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(opener));
  });

  it("ActionDialog gives the focus back after Escape", async () => {
    render(<OpenedAction />);
    const opener = await openFrom("Suspend");
    fireEvent.keyDown(screen.getByRole("dialog"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(opener));
  });

  it("ActionDialog leaves the focus where the caller put it", async () => {
    render(<OpenedAction elsewhere />);
    await openFrom("Suspend");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Players" })));
  });

  it("CommandDialog gives the focus back after Cancel and after Escape", async () => {
    render(<OpenedCommand />);
    let opener = await openFrom("End membership");
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(opener));

    opener = await openFrom("End membership");
    fireEvent.keyDown(screen.getByRole("dialog"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(opener));
  });
});

"use client";

import { useLayoutEffect, useRef } from "react";

/**
 * Where a dialog's focus goes when it closes. Radix gives it back to the dialog's `DialogTrigger`, but our dialogs open
 * from plain buttons and menu items without one, so the focus fell to the page's body after Cancel or Escape
 * (S07-T6b-1 re-review N1). This remembers what had the focus when the dialog opened and gives it back, unless the
 * caller's own `onCloseAutoFocus` already moved it (it calls `preventDefault`) or that element has left the page.
 */
export function useReturnFocus(open: boolean, onCloseAutoFocus?: (event: Event) => void): (event: Event) => void {
  const opener = useRef<HTMLElement | null>(null);
  // A layout effect runs before the dialog's own effects move the focus into it.
  useLayoutEffect(() => {
    if (open) {
      const active = document.activeElement;
      opener.current = active instanceof HTMLElement && active !== document.body ? active : null;
    }
  }, [open]);
  return (event: Event) => {
    onCloseAutoFocus?.(event);
    const target = opener.current;
    if (!event.defaultPrevented && target?.isConnected) {
      event.preventDefault();
      target.focus();
    }
  };
}

import { useLayoutEffect, useRef, type RefObject } from "react";

/**
 * Shows a <dialog> as a modal for as long as it's rendered: the browser traps focus and makes the page inert. A layout
 * effect, because closing gives focus back to where it was only while the element is still in the page.
 */
export function useModalDialog(): RefObject<HTMLDialogElement | null> {
  const dialog = useRef<HTMLDialogElement>(null);
  useLayoutEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => element?.close();
  }, []);
  return dialog;
}

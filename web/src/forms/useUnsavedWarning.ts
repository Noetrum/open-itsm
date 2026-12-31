import { useBlocker } from "@tanstack/react-router";
import { confirmAction } from "@/components/ui/confirm";

/**
 * Asks before leaving the page while `dirty`, and has the browser ask before closing or reloading it. Navigate with
 * `ignoreBlocker` after a successful save.
 */
export function useUnsavedWarning(dirty: boolean): void {
  useBlocker({
    disabled: !dirty,
    enableBeforeUnload: dirty,
    shouldBlockFn: async ({ current, next }) =>
      current.pathname !== next.pathname &&
      !(await confirmAction({ title: "Leave without saving?", description: "What you've entered on this page will be lost.", action: "Leave", cancel: "Stay" })),
  });
}

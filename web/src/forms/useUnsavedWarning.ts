import { useBlocker } from "@tanstack/react-router";
import { confirmAction } from "@/components/ui/confirm";
import { t } from "@/i18n/i18n";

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
      !(await confirmAction({ title: t("Leave without saving?"), description: t("What you've entered on this page will be lost."), action: t("Leave"), cancel: t("Stay") })),
  });
}

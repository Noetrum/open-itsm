import { CircleCheck, X } from "lucide-react";
import { useSyncExternalStore } from "react";
import { dismissToast, subscribeToasts, toastMessages } from "./toast";
import { t } from "@/i18n/i18n";

/** Shows what toast() says. Always in the page, because screen readers only announce changes to a region they know. */
export function Toaster() {
  const messages = useSyncExternalStore(subscribeToasts, toastMessages);
  return (
    <div role="status" aria-label={t("Messages")} className="pointer-events-none fixed right-4 bottom-4 left-4 z-50 grid justify-items-end gap-2">
      {messages.map((m) => (
        <div key={m.id} className="pointer-events-auto flex max-w-sm items-center gap-3 rounded-md border bg-background py-2 pr-2 pl-3 text-sm shadow-lg">
          <CircleCheck aria-hidden="true" className="size-4 shrink-0 text-emerald-600 dark:text-emerald-400" />
          <span className="min-w-0 break-words">{m.text}</span>
          <button type="button" aria-label={t("Dismiss")} className="cursor-pointer rounded p-1 text-muted-foreground hover:bg-muted hover:text-foreground" onClick={() => dismissToast(m.id)}>
            <X aria-hidden="true" className="size-4" />
          </button>
        </div>
      ))}
    </div>
  );
}

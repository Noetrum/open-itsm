import { useId, useSyncExternalStore } from "react";
import { Button } from "./button";
import { pendingConfirm, subscribeConfirm, type PendingConfirm } from "./confirm";
import { useModalDialog } from "./useModalDialog";
import { t } from "@/i18n/i18n";

function Dialog({ request }: { request: PendingConfirm }) {
  const id = useId();
  const dialog = useModalDialog();

  return (
    <dialog
      ref={dialog}
      aria-labelledby={`${id}-title`}
      aria-describedby={request.description ? `${id}-description` : undefined}
      className="m-auto w-[calc(100%-2rem)] max-w-md rounded-lg border bg-background p-6 text-foreground shadow-xl backdrop:bg-black/50"
      onCancel={(e) => {
        e.preventDefault();
        request.resolve(false);
      }}
      onClick={(e) => {
        if (e.target === e.currentTarget) request.resolve(false);
      }}
    >
      <h2 id={`${id}-title`} className="text-lg font-semibold break-words">
        {request.title}
      </h2>
      {request.description && (
        <p id={`${id}-description`} className="mt-2 text-sm text-muted-foreground">
          {request.description}
        </p>
      )}
      <div className="mt-6 flex flex-wrap justify-end gap-2">
        {/* First, so it starts with the focus. */}
        <Button variant="outline" onClick={() => request.resolve(false)}>
          {request.cancel ?? t("Cancel")}
        </Button>
        <Button variant={request.destructive === false ? "default" : "destructive"} onClick={() => request.resolve(true)}>
          {request.action}
        </Button>
      </div>
    </dialog>
  );
}

/** Shows what confirmAction asks. */
export function ConfirmDialog() {
  const request = useSyncExternalStore(subscribeConfirm, pendingConfirm);
  return request && <Dialog request={request} />;
}

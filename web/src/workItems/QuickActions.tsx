import { useState } from "react";
import { useQuickActionsForType, useUpdateWorkItem, type QuickAction } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { quickActionError } from "@/quickActions/quickActionModel";

/** One-click edits configured for the item's type, applied as the signed-in person with the item's ETag. */
export function QuickActions({ workItemId, typeKey, etag }: { workItemId: string; typeKey: string; etag: string | undefined }) {
  const actions = useQuickActionsForType(typeKey);
  const update = useUpdateWorkItem(workItemId);
  const [applying, setApplying] = useState<QuickAction | null>(null);

  if (!actions.data || actions.data.length === 0) return null;

  const apply = (action: QuickAction) => {
    setApplying(action);
    update.mutate({ etag, patch: action.patch });
  };

  return (
    <div className="grid gap-2">
      <div role="group" aria-label="Quick actions" className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-medium text-muted-foreground">Quick actions</span>
        {actions.data.map((action) => (
          <Button key={action.key} variant="outline" size="sm" disabled={update.isPending} onClick={() => apply(action)}>
            {update.isPending && applying?.key === action.key ? "Applying…" : action.name}
          </Button>
        ))}
      </div>
      {update.isError && applying && (
        <p role="alert" className="text-sm text-destructive">
          “{applying.name}” wasn&apos;t applied. {quickActionError(update.error)}
        </p>
      )}
    </div>
  );
}

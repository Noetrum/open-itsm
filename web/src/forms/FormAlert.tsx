import { CircleAlert } from "lucide-react";
import type { ReactNode } from "react";

/** Why a form wasn't saved, when the reason doesn't belong to one field. */
export function FormAlert({ children }: { children: ReactNode }) {
  return (
    <div role="alert" className="flex items-start gap-2.5 rounded-md border border-destructive bg-background px-3 py-2.5 text-sm text-destructive">
      <CircleAlert className="mt-0.5 size-4 shrink-0" aria-hidden="true" />
      <div className="grid min-w-0 gap-1">{children}</div>
    </div>
  );
}

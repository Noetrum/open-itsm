import type { ReactNode } from "react";

/** A form's buttons. They stay in view at the bottom of the window while a long form scrolls. */
export function FormActions({ children }: { children: ReactNode }) {
  return <div className="form-actions sticky bottom-0 z-10 -mb-3 flex flex-wrap gap-2 border-t bg-background py-3">{children}</div>;
}

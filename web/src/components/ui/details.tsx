import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

/**
 * A record's values, each next to its label, with a thin line between rows. Labels stand out by color alone. `className` can put them in two
 * columns with `sm:grid-cols-2`; one left alone on its line then takes all of it.
 */
export function DetailList({ className, children }: { className?: string; children: ReactNode }) {
  return <dl className={cn("detail-list grid gap-x-8 overflow-hidden text-sm", className)}>{children}</dl>;
}

/** One value of a DetailList. `wide` puts a long text under its label, over the full width. Without a value it shows a dash. */
export function Detail({ label, wide = false, children }: { label: ReactNode; wide?: boolean; children?: ReactNode }) {
  return (
    <div className={cn("grid min-w-0 border-b py-2", wide ? "col-span-full" : "grid-cols-[minmax(7rem,2fr)_3fr] gap-x-3")}>
      <dt className="min-w-0 text-xs leading-5 font-semibold break-words text-label">{label}</dt>
      <dd className="min-w-0 break-words whitespace-pre-wrap">{children === undefined || children === null || children === "" ? "—" : children}</dd>
    </div>
  );
}

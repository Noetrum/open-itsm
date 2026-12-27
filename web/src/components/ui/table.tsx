import type { HTMLAttributes, TdHTMLAttributes, ThHTMLAttributes } from "react";
import { cn } from "@/lib/utils";

export function Table({ className, ...props }: HTMLAttributes<HTMLTableElement>) {
  return (
    // relative: keeps screen-reader-only text, which is absolutely positioned, inside the scrolling area.
    <div className="relative overflow-x-auto rounded-md border border-border bg-background shadow-sm">
      <table className={cn("w-full text-sm", className)} {...props} />
    </div>
  );
}

export const TableHeader = (props: HTMLAttributes<HTMLTableSectionElement>) => <thead className="bg-muted" {...props} />;
export const TableBody = (props: HTMLAttributes<HTMLTableSectionElement>) => <tbody {...props} />;
/** Body rows alternate in color, so a line is easy to follow across. */
export const TableRow = ({ className, ...props }: HTMLAttributes<HTMLTableRowElement>) => (
  <tr className={cn("border-b border-border transition-colors last:border-0 [tbody_&]:even:bg-muted/70 [tbody_&]:hover:bg-accent", className)} {...props} />
);
export const TableHead = ({ className, ...props }: ThHTMLAttributes<HTMLTableCellElement>) => (
  <th className={cn("px-3 py-2 text-left text-xs font-semibold tracking-wide text-muted-foreground uppercase", className)} {...props} />
);
export const TableCell = ({ className, ...props }: TdHTMLAttributes<HTMLTableCellElement>) => (
  <td className={cn("px-3 py-2", className)} {...props} />
);

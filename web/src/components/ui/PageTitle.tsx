import type { HTMLAttributes } from "react";
import { cn } from "@/lib/utils";

/** The page's h1, which also names the document (a11y/usePageAnnouncements). */
export function PageTitle({ className, ...props }: HTMLAttributes<HTMLHeadingElement>) {
  return <h1 className={cn("flex flex-wrap items-center gap-x-2 gap-y-1 text-2xl font-semibold tracking-tight break-words", className)} {...props} />;
}

import type { HTMLAttributes } from "react";
import { cn } from "@/lib/utils";

export function Card({ className, ...props }: HTMLAttributes<HTMLDivElement>) {
  return <div className={cn("rounded-md border border-border bg-background p-5 shadow-sm", className)} {...props} />;
}

/** A card's heading, marked with the accent color. */
export function CardTitle({ className, ...props }: HTMLAttributes<HTMLHeadingElement>) {
  return <h2 className={cn("flex flex-wrap items-center gap-2 font-semibold text-label before:h-4 before:w-1 before:shrink-0 before:rounded-full before:bg-primary", className)} {...props} />;
}

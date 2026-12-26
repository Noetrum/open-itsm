import type { HTMLAttributes } from "react";
import { cn } from "@/lib/utils";

/** Tones for meaning, readable in light and dark mode. */
const badgeTones = {
  neutral: "bg-slate-100 text-slate-700 ring-slate-300/60 dark:bg-slate-800 dark:text-slate-200 dark:ring-slate-600/60",
  info: "bg-sky-100 text-sky-800 ring-sky-300/60 dark:bg-sky-950 dark:text-sky-200 dark:ring-sky-700/60",
  accent: "bg-indigo-100 text-indigo-800 ring-indigo-300/60 dark:bg-indigo-950 dark:text-indigo-200 dark:ring-indigo-700/60",
  success: "bg-emerald-100 text-emerald-800 ring-emerald-300/60 dark:bg-emerald-950 dark:text-emerald-200 dark:ring-emerald-700/60",
  warning: "bg-amber-100 text-amber-800 ring-amber-300/60 dark:bg-amber-950 dark:text-amber-200 dark:ring-amber-700/60",
  caution: "bg-orange-100 text-orange-800 ring-orange-300/60 dark:bg-orange-950 dark:text-orange-200 dark:ring-orange-700/60",
  danger: "bg-red-100 text-red-800 ring-red-300/60 dark:bg-red-950 dark:text-red-200 dark:ring-red-700/60",
} as const;

export type BadgeTone = keyof typeof badgeTones;

export function Badge({ tone = "neutral", className, ...props }: HTMLAttributes<HTMLSpanElement> & { tone?: BadgeTone }) {
  return (
    <span
      data-tone={tone}
      className={cn("inline-flex items-center rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap ring-1 ring-inset", badgeTones[tone], className)}
      {...props}
    />
  );
}

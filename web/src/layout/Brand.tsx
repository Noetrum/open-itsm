import { cn } from "@/lib/utils";

/** Decorative image: the product name is always written, or read out, next to it. */
export function Logo({ className }: { className?: string }) {
  return <img src="/noetrum.svg" alt="" className={cn("size-7", className)} />;
}

export function Brand({ compact = false }: { compact?: boolean }) {
  return (
    <span className="flex items-center gap-2 text-base font-semibold">
      <Logo />
      <span className={compact ? "sr-only" : undefined}>Noetrum</span>
    </span>
  );
}

import { Link } from "@tanstack/react-router";
import { cn } from "@/lib/utils";

/** Decorative image: the product name is always written, or read out, next to it. */
export function Logo({ className }: { className?: string }) {
  return <img src="/noetrum.svg" alt="" className={cn("size-7", className)} />;
}

/** Links to the start page: the home page someone chose, or else the console for staff and the portal for everyone else (routes/HomeRedirect). */
export function Brand({ compact = false }: { compact?: boolean }) {
  return (
    <Link to="/" className="flex items-center gap-2 rounded-md text-base font-semibold">
      <Logo />
      <span className={compact ? "sr-only" : undefined}>Noetrum</span>
    </Link>
  );
}

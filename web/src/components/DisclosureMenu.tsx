import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { Button, type ButtonProps } from "@/components/ui/button";
import { cn } from "@/lib/utils";

interface DisclosureMenuProps {
  label: string;
  variant?: ButtonProps["variant"];
  className?: string;
  panelClassName?: string;
  /** Plain links, so they keep working as links: open in a new tab, copy the address. */
  children: ReactNode;
}

/** A button that shows a panel of links. Escape, tabbing out, clicking elsewhere and following a link close it. */
export function DisclosureMenu({ label, variant, className, panelClassName, children }: DisclosureMenuProps) {
  const id = useId();
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    const onPointerDown = (e: PointerEvent) => {
      if (!root.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("pointerdown", onPointerDown);
    return () => document.removeEventListener("pointerdown", onPointerDown);
  }, [open]);

  return (
    <div
      ref={root}
      className="relative"
      onKeyDown={(e) => {
        if (e.key !== "Escape" || !open) return;
        setOpen(false);
        button.current?.focus();
      }}
      onBlur={(e) => {
        // Tabbing out closes it; a click on something that takes no focus is the listener's business.
        if (e.relatedTarget && !root.current?.contains(e.relatedTarget)) setOpen(false);
      }}
    >
      <Button ref={button} variant={variant} className={className} aria-expanded={open} aria-controls={open ? id : undefined} onClick={() => setOpen(!open)}>
        {label} <span aria-hidden="true">▾</span>
      </Button>
      {open && (
        <div
          id={id}
          className={cn("absolute z-20 mt-1 min-w-52 rounded-md border border-border bg-background p-1 text-foreground shadow-lg", panelClassName)}
          onClick={(e) => {
            if ((e.target as Element).closest("a")) setOpen(false);
          }}
        >
          {children}
        </div>
      )}
    </div>
  );
}

export const menuLink = "block rounded px-3 py-2 text-sm hover:bg-accent focus-visible:bg-accent";

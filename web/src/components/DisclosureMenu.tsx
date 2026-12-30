import { ChevronDown } from "lucide-react";
import { useEffect, useId, useRef, useState, type ReactNode } from "react";
import { Button, type ButtonProps } from "@/components/ui/button";
import { cn } from "@/lib/utils";

interface DisclosureMenuProps {
  label: ReactNode;
  /** Needed when the label is only an icon. */
  ariaLabel?: string;
  size?: ButtonProps["size"];
  chevron?: boolean;
  variant?: ButtonProps["variant"];
  className?: string;
  panelClassName?: string;
  /** Plain links, so they keep working as links: open in a new tab, copy the address. */
  children: ReactNode;
}

/** A button that shows a panel, mostly of links. Escape, tabbing out, clicking elsewhere and following a link close it. */
export function DisclosureMenu({ label, ariaLabel, size, chevron = true, variant, className, panelClassName, children }: DisclosureMenuProps) {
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
      <Button ref={button} variant={variant} size={size} className={className} aria-label={ariaLabel} aria-expanded={open} aria-controls={open ? id : undefined} onClick={() => setOpen(!open)}>
        {label}
        {chevron && <ChevronDown aria-hidden="true" />}
      </Button>
      {open && (
        <div
          id={id}
          className={cn("absolute z-20 mt-1 min-w-52 rounded-md border border-border bg-background p-1 text-foreground shadow-lg", panelClassName)}
          onClick={(e) => {
            if ((e.target as Element).closest("a, [data-menu-item]")) setOpen(false);
          }}
        >
          {children}
        </div>
      )}
    </div>
  );
}

/** For links, and for buttons marked `data-menu-item`, which also close the menu. */
export const menuLink = "block w-full cursor-pointer rounded px-3 py-2 text-left text-sm hover:bg-accent focus-visible:bg-accent disabled:opacity-50";

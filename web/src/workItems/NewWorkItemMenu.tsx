import { Link } from "@tanstack/react-router";
import { useEffect, useId, useRef, useState } from "react";
import { useMe, useTypes } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { canCreate, creatableTypes } from "./creatableTypes";

/** "New" with every type of work item to raise. Hidden from people who can't create any. */
export function NewWorkItemMenu() {
  const me = useMe();
  const types = useTypes();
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

  if (!canCreate(me.data)) return null;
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
      <Button ref={button} aria-expanded={open} aria-controls={id} onClick={() => setOpen(!open)}>
        New <span aria-hidden="true">▾</span>
      </Button>
      {open && (
        <div id={id} className="absolute right-0 z-20 mt-1 min-w-52 rounded-md border border-border bg-background p-1 shadow-lg">
          {types.isError ? (
            <p role="alert" className="px-3 py-2 text-sm text-destructive">
              {types.error.message}
            </p>
          ) : types.isPending ? (
            <p role="status" className="px-3 py-2 text-sm text-muted-foreground">Loading…</p>
          ) : (
            <ul>
              {creatableTypes(types.data).map((t) => (
                <li key={t.key}>
                  <Link to="/work-items/new" search={{ type: t.key }} className="block rounded px-3 py-2 text-sm hover:bg-accent focus-visible:bg-accent">
                    {t.name}
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}

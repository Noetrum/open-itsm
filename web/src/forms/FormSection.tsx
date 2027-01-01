import type { LucideIcon } from "lucide-react";
import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

interface FormSectionProps {
  title: string;
  icon: LucideIcon;
  /** One line on what the section is for. */
  description?: ReactNode;
  /** The layout of the fields, such as `sm:grid-cols-2`. */
  className?: string;
  children: ReactNode;
}

/** A titled group of related fields: a tinted heading with an icon, and the fields under it. */
export function FormSection({ title, icon: Icon, description, className, children }: FormSectionProps) {
  return (
    <fieldset className="min-w-0 rounded-md border border-primary/30 bg-muted/60">
      {/* Floated, because browsers draw a legend that isn't on top of the fieldset's border. */}
      <legend className="float-left flex w-full items-center gap-2.5 rounded-t-md border-b border-primary/30 bg-accent px-4 py-2.5 text-sm font-semibold text-label">
        <span className="grid size-7 shrink-0 place-items-center rounded-md bg-primary text-primary-foreground" aria-hidden="true">
          <Icon className="size-4" />
        </span>
        {title}
      </legend>
      <div className="clear-both p-4">
        {description && <p className="mb-4 text-xs text-muted-foreground">{description}</p>}
        <div className={cn("grid items-start gap-4", className)}>{children}</div>
      </div>
    </fieldset>
  );
}

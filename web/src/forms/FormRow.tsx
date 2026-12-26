import type { ReactNode } from "react";
import { Label } from "@/components/ui/label";

interface FormRowProps {
  id: string;
  label: string;
  hint?: string | null;
  required?: boolean;
  message?: string;
  children: ReactNode;
}

/** A labelled input with its hint and error message (`{id}-message`, for aria-describedby). */
export function FormRow({ id, label, hint, required = false, message, children }: FormRowProps) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>
        {label}
        {required && (
          <span className="text-destructive" aria-label="required">
            {" "}
            *
          </span>
        )}
      </Label>
      {children}
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
      {message && (
        <p id={`${id}-message`} className="text-sm text-destructive">
          {message}
        </p>
      )}
    </div>
  );
}

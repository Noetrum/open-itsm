import type { ReactNode } from "react";
import { Label } from "@/components/ui/label";
import { FieldError } from "./FieldError";
import { RequiredMark } from "./RequiredMark";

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
    <div className="grid min-w-0 grid-cols-1 content-start gap-1.5">
      <Label htmlFor={id}>
        {label}
        {required && <RequiredMark />}
      </Label>
      {children}
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
      <FieldError id={id} message={message} />
    </div>
  );
}

import type { FormEvent } from "react";

/** After a form is submitted with mistakes, goes to the first one; its message is read with the field. */
export function focusFirstError(event: FormEvent<HTMLElement>): void {
  const form = event.target;
  if (!(form instanceof HTMLFormElement)) return;
  // The form's own handler has set its errors by now, but they render after this event.
  requestAnimationFrame(() => form.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus());
}

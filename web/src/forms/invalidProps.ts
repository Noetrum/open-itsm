/** Marks a field invalid and ties it to its `FieldError`, so screen readers read the message with the field. */
export function invalidProps(id: string, message: string | undefined, hintId?: string) {
  const describedBy = [hintId, message && `${id}-message`].filter(Boolean).join(" ");
  return { "aria-invalid": message ? (true as const) : undefined, "aria-describedby": describedBy || undefined };
}

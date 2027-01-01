/** An ISO instant as a `datetime-local` input value in the browser's time zone; empty when unset or invalid. */
export function toLocalInput(value: unknown): string {
  if (typeof value !== "string") return "";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 16);
}

/** The instant a `datetime-local` value stands for, or null when empty. The input has no seconds, so an unchanged value keeps `original`. */
export function fromLocalInput(local: string, original?: string | null): string | null {
  if (local === "") return null;
  return original && local === toLocalInput(original) ? original : new Date(local).toISOString();
}

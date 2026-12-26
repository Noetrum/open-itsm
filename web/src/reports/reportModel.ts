/** "45 min", "5.2 h" or "3.1 days", for a mean time to resolve. */
export function formatHours(hours: number | null | undefined): string {
  if (hours === null || hours === undefined) return "—";
  if (hours < 1) return `${Math.round(hours * 60)} min`;
  if (hours < 48) return `${hours.toFixed(1)} h`;
  return `${(hours / 24).toFixed(1)} days`;
}

/** A round axis maximum at or above `value` (1, 2, 5 × 10ⁿ), so the top gridline reads cleanly. */
export function niceMax(value: number): number {
  if (value <= 0) return 1;
  const magnitude = 10 ** Math.floor(Math.log10(value));
  const step = [1, 2, 5, 10].find((m) => m * magnitude >= value) ?? 10;
  return step * magnitude;
}

const stateLabels: Record<string, string> = { New: "New", Open: "In progress", Pending: "Pending" };

/** Readable labels for report keys; unknown keys are shown as they are. */
export function countLabel(dimension: "state" | "priority" | "type", key: string, typeNames: ReadonlyMap<string, string>): string {
  if (dimension === "state") return stateLabels[key] ?? key;
  if (dimension === "priority") return `P${key}`;
  return typeNames.get(key) ?? key;
}

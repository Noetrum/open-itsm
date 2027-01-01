/** Midnight, here, that many days from now. */
export function startOfDayIn(days: number, now = new Date()): string {
  return new Date(now.getFullYear(), now.getMonth(), now.getDate() + days).toISOString();
}

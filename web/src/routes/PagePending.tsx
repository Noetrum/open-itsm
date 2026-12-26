/** Shown while a page's code loads on first visit (and while loaders run). */
export function PagePending() {
  return <p className="text-sm text-muted-foreground">Loading…</p>;
}

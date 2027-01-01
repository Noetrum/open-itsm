const appName = "Noetrum";

let page = "";
const counts = new Map<string, number>();

function write(): void {
  const waiting = [...counts.values()].reduce((sum, n) => sum + n, 0);
  const title = (waiting > 0 ? `(${waiting}) ` : "") + (page ? `${page} · ${appName}` : appName);
  // Writing the same title again makes some screen readers repeat it.
  if (document.title !== title) document.title = title;
}

/** Names the document after the page. Empty for a page without a name. */
export function setPageName(name: string): void {
  page = name;
  write();
}

/** Puts how many things wait for the person in front of the page's name, to see from another tab. Each `source` has its own number. */
export function setWaitingCount(source: string, count: number): void {
  counts.set(source, count);
  write();
}

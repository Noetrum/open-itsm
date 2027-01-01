import type { Impact } from "@/api/queries";
import { relationshipPhrase } from "./cmdbModel";

export const nodeSize = { width: 188, height: 48 } as const;
const gap = { column: 72, row: 12 } as const;

export interface PlacedItem {
  item: Impact["items"][number];
  x: number;
  y: number;
}

export interface PlacedLink {
  key: string;
  /** The ends, nearest to the start first. */
  from: string;
  to: string;
  path: string;
}

const middle = (p: PlacedItem) => p.y + nodeSize.height / 2;

function pathBetween(a: PlacedItem, b: PlacedItem): string {
  const startX = a.x + nodeSize.width;
  // Items in one column are joined around its right side.
  if (a.item.step === b.item.step) return `M${startX} ${middle(a)}C${startX + 40} ${middle(a)} ${startX + 40} ${middle(b)} ${startX} ${middle(b)}`;
  const half = gap.column / 2;
  return `M${startX} ${middle(a)}C${startX + half} ${middle(a)} ${b.x - half} ${middle(b)} ${b.x} ${middle(b)}`;
}

/** Places items in a column per step, each near what it's linked to, so few lines cross. */
export function layOut({ items, links }: Pick<Impact, "items" | "links">): { items: PlacedItem[]; links: PlacedLink[]; width: number; height: number } {
  const neighbors = new Map<string, string[]>();
  const join = (a: string, b: string) => neighbors.set(a, [...(neighbors.get(a) ?? []), b]);
  for (const l of links) {
    join(l.sourceId, l.targetId);
    join(l.targetId, l.sourceId);
  }

  const columns: Impact["items"][number][][] = [];
  for (const item of items) (columns[item.step] ??= []).push(item);
  const placed = new Map<string, PlacedItem>();
  const columnHeight = (count: number) => count * (nodeSize.height + gap.row) - gap.row;
  const height = Math.max(nodeSize.height, ...columns.map((c) => columnHeight(c.length)));

  columns.forEach((column, step) => {
    const near = new Map(
      column.map((item) => {
        const before = (neighbors.get(item.id) ?? []).flatMap((id) => placed.get(id)?.y ?? []);
        return [item.id, before.length === 0 ? 0 : before.reduce((sum, y) => sum + y, 0) / before.length];
      }),
    );
    const sorted = column.toSorted((a, b) => (near.get(a.id) ?? 0) - (near.get(b.id) ?? 0) || a.name.localeCompare(b.name));
    const top = (height - columnHeight(sorted.length)) / 2;
    sorted.forEach((item, row) => placed.set(item.id, { item, x: step * (nodeSize.width + gap.column), y: top + row * (nodeSize.height + gap.row) }));
  });

  const placedLinks = links.flatMap((l, i) => {
    const source = placed.get(l.sourceId);
    const target = placed.get(l.targetId);
    if (!source || !target) return [];
    const [a, b] = source.item.step <= target.item.step ? [source, target] : [target, source];
    return [{ key: `${i}`, from: a.item.id, to: b.item.id, path: pathBetween(a, b) }];
  });
  // Room at the right for the lines around the last column.
  return { items: [...placed.values()], links: placedLinks, width: columns.length * (nodeSize.width + gap.column) - gap.column + 32, height };
}

/** Why an item is on the map, such as "runs on web-01": its relationships with items nearer the start. */
export function reasonsFor({ items, links }: Pick<Impact, "items" | "links">, item: Impact["items"][number]): string[] {
  const byId = new Map(items.map((i) => [i.id, i]));
  return links.flatMap((l) => {
    const outgoing = l.sourceId === item.id;
    if (!outgoing && l.targetId !== item.id) return [];
    const other = byId.get(outgoing ? l.targetId : l.sourceId);
    return other && other.step < item.step ? [`${relationshipPhrase(l.kind, outgoing ? "Outgoing" : "Incoming")} ${other.name}`] : [];
  });
}

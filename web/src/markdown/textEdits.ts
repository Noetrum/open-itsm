import { t } from "@/i18n/i18n";
/** Text and what's selected in it; the edits below return the same after a toolbar button or shortcut. */
export interface Selected {
  text: string;
  start: number;
  end: number;
}

/** Replaces `from..to` with `insert`, then selects `start..end` of the new text. Small enough to undo as one step. */
export interface Edit {
  from: number;
  to: number;
  insert: string;
  start: number;
  end: number;
}

export type LineStyle = "heading" | "bullets" | "numbers" | "quote";

/** Wraps the selection in a marker such as `**`, or unwraps it when it's already wrapped. */
export function toggleInline({ text, start, end }: Selected, marker: string, placeholder: string): Edit {
  const n = marker.length;
  const selected = text.slice(start, end);
  const markerChar = marker[0];
  // `*` next to another `*` belongs to bold, not italic. Three together are both, so either can come off.
  const runBefore = runLength(text, start - 1, -1, markerChar);
  const runAfter = runLength(text, end, 1, markerChar);
  const wraps = (run: number) => (n === 1 ? run === 1 || run >= 3 : run >= n);
  if (wraps(runBefore) && wraps(runAfter)) {
    return { from: start - n, to: end + n, insert: selected, start: start - n, end: end - n };
  }
  // Spaces inside the markers would stop them from working, so they stay outside.
  const lead = selected.length - selected.trimStart().length;
  const core = selected.trim();
  if (core === "") {
    const at = start + n;
    return { from: start, to: end, insert: `${marker}${placeholder}${marker}${selected}`, start: at, end: at + placeholder.length };
  }
  const trail = selected.slice(lead + core.length);
  const at = start + lead + n;
  return { from: start, to: end, insert: `${selected.slice(0, lead)}${marker}${core}${marker}${trail}`, start: at, end: at + core.length };
}

function runLength(text: string, index: number, step: 1 | -1, char: string): number {
  let n = 0;
  while (text[index + n * step] === char) n++;
  return n;
}

const linePatterns: Record<LineStyle, RegExp> = {
  heading: /^#{1,6} /,
  bullets: /^[-*+] /,
  numbers: /^\d+[.)] /,
  quote: /^> ?/,
};

const prefixOf = (style: LineStyle, index: number) => ({ heading: "## ", bullets: "- ", numbers: `${index + 1}. `, quote: "> " })[style];

/** Starts every selected line with the style's marker, or removes it when they all have it already. */
export function toggleLines({ text, start, end }: Selected, style: LineStyle): Edit {
  const from = text.lastIndexOf("\n", start - 1) + 1;
  // A selection ending just after a line break doesn't include the next line.
  const last = end > start && text[end - 1] === "\n" ? end - 1 : end;
  const next = text.indexOf("\n", last);
  const to = next === -1 ? text.length : next;
  const lines = text.slice(from, to).split("\n");
  const pattern = linePatterns[style];
  const filled = lines.filter((l) => l.trim() !== "");
  const on = filled.length > 0 && filled.every((l) => pattern.test(l));
  // Switching between list kinds replaces the marker instead of stacking a second one.
  const strip = (line: string) => (style === "quote" ? line : line.replace(linePatterns.bullets, "").replace(linePatterns.numbers, "").replace(linePatterns.heading, ""));
  let n = 0;
  const changed = lines.map((line) => {
    if (on) return line.replace(pattern, "");
    if (line.trim() === "" && lines.length > 1) return line;
    return prefixOf(style, n++) + strip(line);
  });
  const insert = changed.join("\n");
  if (start === end) {
    const caret = Math.max(from, start + insert.length - (to - from));
    return { from, to, insert, start: caret, end: caret };
  }
  return { from, to, insert, start: from, end: from + insert.length };
}

/** `[text](address)`, with the part still to be filled in selected. A selected web address becomes the link's address. */
export function insertLink({ text, start, end }: Selected): Edit {
  const selected = text.slice(start, end);
  const address = "https://";
  const placeholder = t("link text");
  if (/^(https?:\/\/|mailto:)\S+$/i.test(selected)) {
    return { from: start, to: end, insert: `[${placeholder}](${selected})`, start: start + 1, end: start + 1 + placeholder.length };
  }
  const label = selected === "" ? placeholder : selected;
  const insert = `[${label}](${address})`;
  const at = start + label.length + 3;
  return selected === "" ? { from: start, to: end, insert, start: start + 1, end: start + 1 + label.length } : { from: start, to: end, insert, start: at, end: at + address.length };
}

/** Puts a block (a code block, a table) on lines of its own, with a blank line either side. */
function insertBlock({ text, start, end }: Selected, block: string, selectFrom: number, selectLength: number): Edit {
  const before = text.slice(0, start);
  const after = text.slice(end);
  const lead = before === "" || before.endsWith("\n\n") ? "" : before.endsWith("\n") ? "\n" : "\n\n";
  const trail = after === "" || after.startsWith("\n\n") ? "" : after.startsWith("\n") ? "\n" : "\n\n";
  const at = start + lead.length + selectFrom;
  return { from: start, to: end, insert: lead + block + trail, start: at, end: at + selectLength };
}

export function insertCodeBlock(value: Selected): Edit {
  const code = value.text.slice(value.start, value.end).replace(/\n$/, "") || t("code");
  // Longer than any fence inside, so the block doesn't end early.
  const longest = Math.max(2, ...(code.match(/`{3,}/g) ?? []).map((f) => f.length));
  const fence = "`".repeat(longest + 1);
  return insertBlock(value, `${fence}\n${code}\n${fence}`, fence.length + 1, code.length);
}

export function insertTable(value: Selected): Edit {
  const at = { ...value, start: value.end };
  const [first, second, cell] = [t("Column 1"), t("Column 2"), t("Text")] as const;
  return insertBlock(at, `| ${first} | ${second} |\n| --- | --- |\n| ${cell} | ${cell} |`, 2, first.length);
}

/** What Enter does inside a list or quote: starts the next item, or ends the list on an empty one. Null means a plain new line. */
export function continueList({ text, start, end }: Selected): Edit | null {
  if (start !== end) return null;
  const from = text.lastIndexOf("\n", start - 1) + 1;
  const match = /^(\s*)(?:([-*+])|(\d{1,9})([.)])|(>)) /.exec(text.slice(from, start));
  if (!match) return null;
  const [marker, indent, bullet, number, dot] = match;
  const next = text.indexOf("\n", start);
  const line = text.slice(from, next === -1 ? text.length : next);
  if (line.trim() === marker.trim()) return { from, to: from + line.length, insert: "", start: from, end: from };
  const prefix = bullet ? `${indent}${bullet} ` : number ? `${indent}${Number(number) + 1}${dot} ` : `${indent}> `;
  return { from: start, to: end, insert: `\n${prefix}`, start: start + 1 + prefix.length, end: start + 1 + prefix.length };
}

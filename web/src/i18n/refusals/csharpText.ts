/** A hole in an interpolated text. What it's called doesn't matter, only where it is. */
export const hole = "{}";

const closing: Readonly<Record<string, string>> = { "(": ")", "[": "]", "{": "}" };

/**
 * The texts in a C# source file, with a {@link hole} for every interpolated value, and texts joined with `+` as one. Texts
 * inside a hole are also listed by themselves. Only for the coverage test: it reads what this repository writes, not all of C#.
 */
export function textsIn(source: string): { text: string; line: number; before: string }[] {
  const found: { text: string; line: number; before: string }[] = [];
  let joined: { text: string; end: number } | undefined;

  const lineAt = (at: number) => source.slice(0, at).split("\n").length;

  /** Reads the text that starts at `at` (its first `$`, `@` or quote) and returns where it ends. */
  function read(at: number): { text: string; end: number } {
    let i = at;
    let dollars = 0;
    let verbatim = false;
    for (; source[i] !== '"'; i++) {
      if (source[i] === "$") dollars++;
      else verbatim = true;
    }
    const quotes = /^"+/.exec(source.slice(i))?.[0].length ?? 1;
    const raw = quotes >= 3 ? quotes : 0;
    i += raw || 1;
    let text = "";
    for (;;) {
      const c = source[i];
      if (c === undefined) throw new Error(`Unfinished text on line ${lineAt(at)}.`);
      if (raw ? source.startsWith('"'.repeat(raw), i) : c === '"' && !(verbatim && source[i + 1] === '"')) return { text, end: i + (raw || 1) };
      if (dollars > 0 && c === "{" && (raw || source[i + 1] !== "{") && source.startsWith("{".repeat(raw ? dollars : 1), i)) {
        i = scan(i + (raw ? dollars : 1), "}") + (raw ? dollars : 1);
        text += hole;
      } else if (!raw && !verbatim && c === "\\") {
        const escape = source[i + 1] ?? "";
        text += { n: "\n", t: "\t", r: "\r", "0": "\0" }[escape] ?? escape;
        i += 2;
      } else {
        const doubled = (verbatim && c === '"') || (dollars > 0 && !raw && (c === "{" || c === "}"));
        text += c;
        i += doubled ? 2 : 1;
      }
    }
  }

  /** Goes through code until `until` closes it, and returns where that is. */
  function scan(from: number, until: string | undefined): number {
    let i = from;
    while (i < source.length) {
      const c = source[i] ?? "";
      if (c === until) return i;
      if (source.startsWith("//", i)) {
        const end = source.indexOf("\n", i);
        i = end < 0 ? source.length : end;
      } else if (source.startsWith("/*", i)) {
        i = source.indexOf("*/", i) + 2;
      } else if (c === "'") {
        i = source.indexOf("'", i + (source[i + 1] === "\\" ? 3 : 2)) + 1;
      } else if (/^[$@]*"/.test(source.slice(i, i + 6))) {
        const { text, end } = read(i);
        const previous = joined;
        if (previous && /^\s*\+\s*$/.test(source.slice(previous.end, i))) {
          const last = found.find((f) => f.text === previous.text);
          if (last) last.text += text;
          joined = { text: previous.text + text, end };
        } else {
          found.push({ text, line: lineAt(i), before: source.slice(Math.max(0, i - 160), i) });
          joined = { text, end };
        }
        i = end;
      } else if (closing[c] !== undefined) {
        i = scan(i + 1, closing[c]) + 1;
      } else {
        i++;
      }
    }
    return i;
  }

  scan(0, undefined);
  return found;
}

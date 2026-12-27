import { describe, expect, it } from "vitest";
import { continueList, insertCodeBlock, insertLink, insertTable, toggleInline, toggleLines, type Edit, type Selected } from "./textEdits";

/** Reads "a [b] c" as text with b selected; "a | b" as a caret. */
function parse(marked: string): Selected {
  const start = marked.search(/[⟦|]/);
  const rest = marked.slice(0, start) + marked.slice(start + 1);
  const end = marked[start] === "|" ? start : rest.indexOf("⟧");
  return { text: end === start && marked[start] === "|" ? rest : rest.slice(0, end) + rest.slice(end + 1), start, end };
}

function show(value: Selected, edit: Edit | null): string | null {
  if (edit === null) return null;
  const text = value.text.slice(0, edit.from) + edit.insert + value.text.slice(edit.to);
  return edit.start === edit.end ? `${text.slice(0, edit.start)}|${text.slice(edit.start)}` : `${text.slice(0, edit.start)}⟦${text.slice(edit.start, edit.end)}⟧${text.slice(edit.end)}`;
}

const after = (marked: string, edit: (s: Selected) => Edit | null) => show(parse(marked), edit(parse(marked)));

describe("toggleInline", () => {
  const bold = (s: Selected) => toggleInline(s, "**", "bold text");
  const italic = (s: Selected) => toggleInline(s, "*", "italic text");

  it("wraps and unwraps the selection", () => {
    expect(after("a ⟦b⟧ c", bold)).toBe("a **⟦b⟧** c");
    expect(after("a **⟦b⟧** c", bold)).toBe("a ⟦b⟧ c");
    expect(after("a | c", bold)).toBe("a **⟦bold text⟧** c");
    expect(after("a⟦ b ⟧c", bold)).toBe("a **⟦b⟧** c");
  });

  it("keeps bold and italic apart", () => {
    expect(after("**⟦b⟧**", italic)).toBe("***⟦b⟧***");
    expect(after("***⟦b⟧***", italic)).toBe("**⟦b⟧**");
    expect(after("***⟦b⟧***", bold)).toBe("*⟦b⟧*");
    expect(after("*⟦b⟧*", bold)).toBe("***⟦b⟧***");
  });
});

describe("toggleLines", () => {
  it("marks every selected line, numbering them, and takes the markers off again", () => {
    expect(after("x\no⟦ne\ntw⟧o\ny", (s) => toggleLines(s, "numbers"))).toBe("x\n⟦1. one\n2. two⟧\ny");
    expect(after("⟦1. one\n2. two⟧", (s) => toggleLines(s, "numbers"))).toBe("⟦one\ntwo⟧");
    expect(after("⟦1. one\n2. two⟧", (s) => toggleLines(s, "bullets"))).toBe("⟦- one\n- two⟧");
    expect(after("⟦one\n⟧two", (s) => toggleLines(s, "bullets"))).toBe("⟦- one⟧\ntwo");
    expect(after("⟦a\n\nb⟧", (s) => toggleLines(s, "numbers"))).toBe("⟦1. a\n\n2. b⟧");
  });

  it("keeps the cursor in place", () => {
    expect(after("Ti|tle", (s) => toggleLines(s, "heading"))).toBe("## Ti|tle");
    expect(after("## Ti|tle", (s) => toggleLines(s, "heading"))).toBe("Ti|tle");
    expect(after("|", (s) => toggleLines(s, "bullets"))).toBe("- |");
    expect(after("- a\n- b|", (s) => toggleLines(s, "quote"))).toBe("- a\n> - b|");
  });
});

describe("inserts", () => {
  it("adds links, selecting the part to fill in", () => {
    expect(after("see ⟦the guide⟧", insertLink)).toBe("see [the guide](⟦https://⟧)");
    expect(after("|", insertLink)).toBe("[⟦link text⟧](https://)");
    expect(after("⟦https://example.com⟧", insertLink)).toBe("[⟦link text⟧](https://example.com)");
  });

  it("puts code and tables in blocks of their own", () => {
    expect(after("a ⟦ls⟧ b", insertCodeBlock)).toBe("a \n\n```\n⟦ls⟧\n```\n\n b");
    expect(after("⟦```x```⟧", insertCodeBlock)).toBe("````\n⟦```x```⟧\n````");
    expect(after("a|", insertTable)).toContain("a\n\n| ⟦Column 1⟧ | Column 2 |\n| --- | --- |");
  });
});

describe("continueList", () => {
  it("starts the next item, or ends the list on an empty one", () => {
    expect(after("- one|", continueList)).toBe("- one\n- |");
    expect(after("  9. one|", continueList)).toBe("  9. one\n  10. |");
    expect(after("> one| more", continueList)).toBe("> one\n> | more");
    expect(after("- one\n- |", continueList)).toBe("- one\n|");
  });

  it("leaves other lines and selections alone", () => {
    expect(after("one|", continueList)).toBeNull();
    expect(after("- ⟦one⟧", continueList)).toBeNull();
    expect(after("|- one", continueList)).toBeNull();
  });
});

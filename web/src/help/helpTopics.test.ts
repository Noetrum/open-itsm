import { readFileSync } from "node:fs";
import { join } from "node:path";
import { afterEach, describe, expect, it } from "vitest";
import { helpTopics, helpUrl, setDocsBaseUrl } from "./helpTopics";

const docsDir = join(import.meta.dirname, "..", "..", "..", "docs", "admin");

/** GitHub's heading anchors: lowercase, punctuation dropped, spaces to hyphens. */
function anchorsOf(markdown: string): Set<string> {
  const anchors = new Set<string>();
  for (const line of markdown.split("\n")) {
    const heading = /^#{1,6}\s+(.+)$/.exec(line);
    if (heading?.[1] === undefined) continue;
    anchors.add(
      heading[1]
        .trim()
        .toLowerCase()
        .replace(/[^\p{L}\p{N}\s_-]/gu, "")
        .replace(/\s/g, "-"),
    );
  }
  return anchors;
}

describe("help topics", () => {
  afterEach(() => setDocsBaseUrl("https://github.com/Noetrum/open-itsm/blob/main/docs/admin/"));

  it.each(Object.entries(helpTopics))("%s points at an existing page and section", (_topic, target) => {
    const [page = "", anchor] = target.split("#");
    const markdown = readFileSync(join(docsDir, page), "utf8");
    if (anchor !== undefined) expect(anchorsOf(markdown)).toContain(anchor);
  });

  it("resolves against the configured base, with or without a trailing slash", () => {
    setDocsBaseUrl("https://docs.example.com/noetrum");
    expect(helpUrl("commands")).toBe("https://docs.example.com/noetrum/configuration.md#commands");
  });
});

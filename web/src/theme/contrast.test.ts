import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

/*
 * The browser isn't here to measure rendered text, so this checks the theme's own colors: every text color on
 * every surface it's used on, in both themes. WCAG AA asks for 4.5:1 (text) and 3:1 (field borders).
 */
const css = readFileSync("src/index.css", "utf8");

type Rgb = [number, number, number];

/** OKLCH to linear sRGB (Björn Ottosson's matrices), clipped to what a screen shows. */
function linearRgb([l, c, h]: Rgb): Rgb {
  const a = c * Math.cos((h * Math.PI) / 180);
  const b = c * Math.sin((h * Math.PI) / 180);
  const L = (l + 0.3963377774 * a + 0.2158037573 * b) ** 3;
  const M = (l - 0.1055613458 * a - 0.0638541728 * b) ** 3;
  const S = (l - 0.0894841775 * a - 1.291485548 * b) ** 3;
  const clip = (v: number) => Math.min(1, Math.max(0, v));
  return [
    clip(4.0767416621 * L - 3.3077115913 * M + 0.2309699292 * S),
    clip(-1.2684380046 * L + 2.6097574011 * M - 0.3413193965 * S),
    clip(-0.0041960863 * L - 0.7034186147 * M + 1.707614701 * S),
  ];
}

function luminance(name: string, theme: "light" | "dark"): number {
  const match = new RegExp(`--color-${name}: light-dark\\(oklch\\(([^)]+)\\), oklch\\(([^)]+)\\)\\)`).exec(css);
  if (!match) throw new Error(`No color '${name}' in index.css.`);
  const [r, g, b] = linearRgb((theme === "light" ? match[1] : match[2]).split(" ").map(Number) as Rgb);
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(one: string, other: string, theme: "light" | "dark"): number {
  const [low, high] = [luminance(one, theme), luminance(other, theme)].sort((a, b) => a - b);
  return (high + 0.05) / (low + 0.05);
}

const surfaces = ["page", "background", "muted", "accent"];

describe.each(["light", "dark"] as const)("%s theme contrast", (theme) => {
  it.each(surfaces)("keeps text and quiet text at 7:1 on %s", (surface) => {
    expect(contrast("foreground", surface, theme)).toBeGreaterThanOrEqual(7);
    expect(contrast("muted-foreground", surface, theme)).toBeGreaterThanOrEqual(7);
    expect(contrast("label", surface, theme)).toBeGreaterThanOrEqual(7);
  });

  it.each(surfaces)("keeps links and errors at 4.5:1 on %s", (surface) => {
    expect(contrast("primary", surface, theme)).toBeGreaterThanOrEqual(4.5);
    expect(contrast("destructive", surface, theme)).toBeGreaterThanOrEqual(4.5);
  });

  it("keeps button, accent and navigation text at 4.5:1", () => {
    expect(contrast("primary-foreground", "primary", theme)).toBeGreaterThanOrEqual(4.5);
    expect(contrast("destructive-foreground", "destructive", theme)).toBeGreaterThanOrEqual(4.5);
    expect(contrast("accent-foreground", "accent", theme)).toBeGreaterThanOrEqual(4.5);
    expect(contrast("nav-foreground", "nav", theme)).toBeGreaterThanOrEqual(4.5);
  });

  it.each(["page", "background", "muted"])("keeps field borders at 3:1 on %s", (surface) => {
    expect(contrast("input", surface, theme)).toBeGreaterThanOrEqual(3);
  });
});

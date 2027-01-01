import { useRef, useState, type KeyboardEvent } from "react";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { MarkdownBody } from "./MarkdownBody";
import { continueList, insertCodeBlock, insertLink, insertTable, toggleInline, toggleLines, type Edit, type Selected } from "./textEdits";
import { t } from "@/i18n/i18n";

interface Tool {
  name: string;
  /** What the button shows; its name is read out and shown as a tooltip. */
  face: string;
  className?: string;
  /** The letter that runs it with Ctrl or Cmd. */
  shortcut?: string;
  edit: (selected: Selected) => Edit;
}

const tools: readonly Tool[] = [
  { name: t("Heading"), face: "H", className: "font-bold", edit: (s) => toggleLines(s, "heading") },
  { name: t("Bold"), face: "B", className: "font-bold", shortcut: "b", edit: (s) => toggleInline(s, "**", t("bold text")) },
  { name: t("Italic"), face: "I", className: "italic font-serif", shortcut: "i", edit: (s) => toggleInline(s, "*", t("italic text")) },
  { name: t("Strikethrough"), face: "S", className: "line-through", edit: (s) => toggleInline(s, "~~", t("struck text")) },
  { name: t("Bullets"), face: t("Bullets"), edit: (s) => toggleLines(s, "bullets") },
  { name: t("Numbered list"), face: t("Numbered"), edit: (s) => toggleLines(s, "numbers") },
  { name: t("Quote"), face: "❝", edit: (s) => toggleLines(s, "quote") },
  { name: t("Code"), face: "<>", className: "font-mono", shortcut: "e", edit: (s) => toggleInline(s, "`", t("code")) },
  { name: t("Code block"), face: "{ }", className: "font-mono", edit: insertCodeBlock },
  { name: t("Link"), face: t("Link"), className: "underline", shortcut: "k", edit: insertLink },
  { name: t("Table"), face: t("Table"), edit: insertTable },
];

const views = [
  { key: "write", label: t("Write") },
  { key: "preview", label: t("Preview") },
  { key: "both", label: t("Side by side") },
] as const;

type View = (typeof views)[number]["key"];

interface MarkdownEditorProps {
  id: string;
  /** Names the toolbar and preview, e.g. "Body". The text box itself is labelled by a <label> for `id`. */
  label: string;
  value: string;
  maxLength?: number;
  onChange: (value: string) => void;
  "aria-invalid"?: true;
  "aria-describedby"?: string;
}

/** Applies an edit as if typed, so the browser's own undo takes it back. */
function applyEdit(box: HTMLTextAreaElement, edit: Edit, onChange: (value: string) => void) {
  box.focus();
  box.setSelectionRange(edit.from, edit.to);
  // Deprecated, but the only way to change a text box that keeps its undo history. It fires input, which React hears.
  const typed = typeof document.execCommand === "function" && document.execCommand(edit.insert === "" ? "delete" : "insertText", false, edit.insert);
  if (!typed) {
    box.setRangeText(edit.insert, edit.from, edit.to, "end");
    onChange(box.value);
  }
  box.setSelectionRange(edit.start, edit.end);
}

/** A Markdown text box with a formatting toolbar, Ctrl/Cmd shortcuts, lists that continue on Enter, and a preview. */
export function MarkdownEditor({ id, label, value, maxLength, onChange, ...aria }: MarkdownEditorProps) {
  const box = useRef<HTMLTextAreaElement>(null);
  const toolbar = useRef<HTMLDivElement>(null);
  const [chosen, setView] = useState<View>("write");
  // A mistake has to be reachable: a hidden box can't take the focus the form gives it.
  const view: View = chosen === "preview" && aria["aria-invalid"] ? "both" : chosen;
  // One toolbar button is in the tab order; the arrow keys move between them.
  const [current, setCurrent] = useState(0);

  const run = (edit: (selected: Selected) => Edit | null): boolean => {
    const el = box.current;
    if (!el) return false;
    const result = edit({ text: el.value, start: el.selectionStart, end: el.selectionEnd });
    if (result === null) return false;
    // Typing stops at the limit, so formatting does too.
    if (maxLength !== undefined && el.value.length - (result.to - result.from) + result.insert.length > maxLength) return true;
    applyEdit(el, result, onChange);
    return true;
  };

  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.nativeEvent.isComposing) return;
    if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey) {
      const tool = tools.find((tool) => tool.shortcut === e.key.toLowerCase());
      if (tool) {
        e.preventDefault();
        run(tool.edit);
      }
    } else if (e.key === "Enter" && !e.shiftKey && !e.altKey && !e.ctrlKey && !e.metaKey && run(continueList)) {
      e.preventDefault();
    }
  };

  const onToolbarKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const last = tools.length - 1;
    const next = { ArrowRight: current === last ? 0 : current + 1, ArrowLeft: current === 0 ? last : current - 1, Home: 0, End: last }[e.key];
    if (next === undefined) return;
    e.preventDefault();
    setCurrent(next);
    toolbar.current?.querySelectorAll("button")[next]?.focus();
  };

  return (
    <div className="grid gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div ref={toolbar} role="toolbar" aria-label={t("{name} formatting", { name: label })} aria-controls={id} className="flex flex-wrap gap-0.5" onKeyDown={onToolbarKeyDown}>
          {tools.map((tool, index) => (
            <Button
              key={tool.name}
              size="sm"
              variant="ghost"
              className={cn("min-w-8 px-2", tool.className)}
              aria-label={tool.name}
              title={tool.shortcut ? `${tool.name} (${t("Ctrl|key")}+${tool.shortcut.toUpperCase()})` : tool.name}
              tabIndex={index === current ? 0 : -1}
              disabled={view === "preview"}
              onFocus={() => setCurrent(index)}
              onClick={() => run(tool.edit)}
            >
              {tool.face}
            </Button>
          ))}
        </div>
        <div role="group" aria-label={t("{name} view", { name: label })} className="flex gap-0.5">
          {views.map((v) => (
            <Button key={v.key} size="sm" variant={view === v.key ? "outline" : "ghost"} aria-pressed={view === v.key} onClick={() => setView(v.key)}>
              {v.label}
            </Button>
          ))}
        </div>
      </div>
      <div className={view === "both" ? "grid gap-3 lg:grid-cols-2" : "grid"}>
        {/* Hidden rather than removed in the preview, so the undo history and the cursor survive. */}
        <Textarea
          ref={box}
          id={id}
          hidden={view === "preview"}
          className="min-h-80 font-mono"
          value={value}
          maxLength={maxLength}
          onChange={(e) => onChange(e.target.value)}
          onKeyDown={onKeyDown}
          {...aria}
        />
        {view !== "write" && (
          <section aria-label={t("{name} preview", { name: label })} className="min-h-80 min-w-0 rounded-md border p-3">
            {value.trim() === "" ? (
              <p className="text-sm text-muted-foreground">{t("Nothing to preview yet.")}</p>
            ) : (
              <MarkdownBody markdown={value} className="article-body break-words text-sm leading-relaxed" />
            )}
          </section>
        )}
      </div>
    </div>
  );
}

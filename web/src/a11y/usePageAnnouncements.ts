import { useEffect, useRef, type RefObject } from "react";

const appName = "Noetrum";

/** The heading's words without its badges and help link, which aren't part of the page's name. */
export function headingText(heading: Element): string {
  const copy = heading.cloneNode(true) as Element;
  copy.querySelectorAll("a, [data-tone]").forEach((e) => e.remove());
  const walker = document.createTreeWalker(copy, NodeFilter.SHOW_TEXT);
  const words: string[] = [];
  while (walker.nextNode()) words.push(walker.currentNode.textContent ?? "");
  return words.join(" ").replace(/\s+/g, " ").trim();
}

/**
 * What a full page load would do for screen reader and keyboard users: name the document after the page's
 * heading, and after navigation move focus to that heading. Pages load their data first, so the heading
 * can appear, or change, well after the route does; hence the observer.
 */
export function usePageAnnouncements(main: RefObject<HTMLElement | null>, path: string | undefined): void {
  const previousPath = useRef(path);
  const used = useRef(false);

  useEffect(() => {
    const onUse = () => {
      used.current = true;
    };
    window.addEventListener("pointerdown", onUse, true);
    window.addEventListener("keydown", onUse, true);
    return () => {
      window.removeEventListener("pointerdown", onUse, true);
      window.removeEventListener("keydown", onUse, true);
    };
  }, []);

  useEffect(() => {
    const element = main.current;
    if (!element) return;
    // Not when the app redirects by itself, such as after sign-in: the browser has just announced the page, and Tab should
    // start at the top, with the skip link.
    let focusPending = used.current && previousPath.current !== path;
    previousPath.current = path;

    const update = () => {
      const heading = element.querySelector("h1");
      if (!heading) {
        document.title = appName;
        return;
      }
      const text = headingText(heading);
      const title = text ? `${text} · ${appName}` : appName;
      if (document.title !== title) document.title = title;
      if (!focusPending) return;
      focusPending = false;
      // The page may have focused a field itself, or the person may have started using it.
      if (element.contains(document.activeElement) && document.activeElement !== element) return;
      heading.tabIndex = -1;
      heading.focus({ preventScroll: true });
    };

    update();
    const observer = new MutationObserver(update);
    observer.observe(element, { childList: true, subtree: true, characterData: true });
    return () => observer.disconnect();
  }, [main, path]);
}

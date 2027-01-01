import { useSyncExternalStore } from "react";

/** Remembered in this browser. Sound is on unless someone turned it off, and that's all that's stored. */
export const chatSoundKey = "noetrum.chatSound";
const lastPlayedKey = "noetrum.chatSound.last";
/** With the app open in several tabs, each notices the same news within its own polling interval. Only the first plays. */
const quietFor = 6_000;

const listeners = new Set<() => void>();

function readOn(): boolean {
  try {
    return window.localStorage.getItem(chatSoundKey) !== "off";
  } catch {
    return true;
  }
}

function setOn(on: boolean): void {
  try {
    if (on) window.localStorage.removeItem(chatSoundKey);
    else window.localStorage.setItem(chatSoundKey, "off");
  } catch {
    // Storage unavailable: it can't be turned off here, but the browser can still mute the tab.
  }
  listeners.forEach((l) => l());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  // Changed in another tab.
  window.addEventListener("storage", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("storage", listener);
  };
}

export function useChatSound(): [on: boolean, setOn: (on: boolean) => void] {
  return [useSyncExternalStore(subscribe, readOn), setOn];
}

function playedJustNow(now: number): boolean {
  try {
    const last = Number(window.localStorage.getItem(lastPlayedKey) ?? 0);
    // A clock set back mustn't silence it for long.
    if (Math.abs(now - last) < quietFor) return true;
    window.localStorage.setItem(lastPlayedKey, String(now));
  } catch {
    // Storage unavailable: another tab may play it too.
  }
  return false;
}

let context: AudioContext | undefined;

/** Two short, soft notes. Made here rather than loaded, so there's no file to fetch or to allow in the security policy. */
export function playChatSound(now = Date.now()): void {
  if (!readOn() || typeof AudioContext === "undefined") return;
  // Browsers hold sound back until someone has used the page, and would then play it late.
  if (!navigator.userActivation?.hasBeenActive || playedJustNow(now)) return;
  context ??= new AudioContext();
  // Without an audio device it can't start. The count in the tab's title still shows the news.
  if (context.state === "suspended") void context.resume().catch(() => undefined);
  for (const [frequency, after] of [[660, 0], [880, 0.14]] as const) {
    const start = context.currentTime + after;
    const note = context.createOscillator();
    const volume = context.createGain();
    note.frequency.value = frequency;
    volume.gain.setValueAtTime(0.0001, start);
    volume.gain.exponentialRampToValueAtTime(0.15, start + 0.02);
    volume.gain.exponentialRampToValueAtTime(0.0001, start + 0.25);
    note.connect(volume).connect(context.destination);
    note.start(start);
    note.stop(start + 0.26);
  }
}

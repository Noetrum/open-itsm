export interface ToastMessage {
  id: number;
  text: string;
}

export const toastDuration = 5000;

let messages: readonly ToastMessage[] = [];
let nextId = 1;
const listeners = new Set<() => void>();

function set(next: readonly ToastMessage[]) {
  messages = next;
  listeners.forEach((l) => l());
}

export const toastMessages = () => messages;

export function subscribeToasts(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export const dismissToast = (id: number) => set(messages.filter((m) => m.id !== id));

/** Says that something worked. Failures belong next to what failed, where they stay until fixed. */
export function toast(text: string): void {
  const id = nextId++;
  set([...messages.slice(-2), { id, text }]);
  setTimeout(() => dismissToast(id), toastDuration);
}

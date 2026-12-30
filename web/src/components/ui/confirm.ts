export interface ConfirmRequest {
  title: string;
  /** What happens as a result. */
  description?: string;
  /** Names the action, such as "Delete rule"; never just "OK". */
  action: string;
  cancel?: string;
  /** False for actions that lose nothing. */
  destructive?: boolean;
}

export interface PendingConfirm extends ConfirmRequest {
  resolve: (confirmed: boolean) => void;
}

let current: PendingConfirm | null = null;
const listeners = new Set<() => void>();

function show(next: PendingConfirm | null) {
  current = next;
  listeners.forEach((l) => l());
}

export const pendingConfirm = () => current;

export function subscribeConfirm(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Asks in the app's own dialog (ConfirmDialog, once in the layout). A second question answers the first with no. */
export function confirmAction(request: ConfirmRequest): Promise<boolean> {
  current?.resolve(false);
  return new Promise((resolve) => {
    const pending: PendingConfirm = {
      ...request,
      resolve: (confirmed) => {
        if (current === pending) show(null);
        resolve(confirmed);
      },
    };
    show(pending);
  });
}

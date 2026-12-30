import { expect, it, vi } from "vitest";
import * as toasts from "@/components/ui/toast";
import { createQueryClient } from "./queryClient";

it("says what succeeded, and nothing for failures or mutations without a message", async () => {
  const toast = vi.spyOn(toasts, "toast").mockReturnValue();
  const client = createQueryClient();
  const run = (mutationFn: () => Promise<unknown>, meta?: Record<string, unknown>) => client.getMutationCache().build(client, { mutationFn, meta }).execute(undefined);

  await run(() => Promise.resolve(1));
  await expect(run(() => Promise.reject(new Error("no")), { success: "Saved." })).rejects.toThrow("no");
  expect(toast).not.toHaveBeenCalled();
  await run(() => Promise.resolve(1), { success: "Rule saved." });
  expect(toast).toHaveBeenCalledExactlyOnceWith("Rule saved.");
});

import { MutationCache, QueryClient } from "@tanstack/react-query";
import { toast } from "@/components/ui/toast";
import { ApiError } from "./client";
import { known } from "@/i18n/i18n";

export function createQueryClient(): QueryClient {
  return new QueryClient({
    // A hook says what its success means (`meta: { success }`), so every page using it gives the same feedback.
    mutationCache: new MutationCache({
      onSuccess: (_data, _variables, _result, mutation) => {
        if (typeof mutation.meta?.success === "string") toast(known(mutation.meta.success));
      },
    }),
    defaultOptions: {
      queries: {
        // Client errors (403, 404, ...) won't fix themselves; only retry transient failures.
        retry: (failures, error) => failures < 2 && !(error instanceof ApiError && error.status < 500),
      },
    },
  });
}

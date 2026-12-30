import { Loading } from "@/components/ui/states";

/** Shown while a page's code loads on first visit (and while loaders run). */
export function PagePending() {
  return <Loading />;
}

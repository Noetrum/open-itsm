import { Navigate } from "@tanstack/react-router";
import { useMe } from "@/api/queries";
import { isStaff } from "@/portal/portalModel";
import { Loading } from "@/components/ui/states";

/** Sends staff to the work item console and everyone else to the self-service portal. */
export function HomeRedirect() {
  const me = useMe();
  if (me.isPending) return <Loading />;
  // If permissions can't be read, the portal is the safe default: it shows only the caller's own requests.
  return <Navigate to={isStaff(me.data) ? "/work-items" : "/portal"} replace />;
}

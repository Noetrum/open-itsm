import { Link } from "@tanstack/react-router";
import { useWorkItemRelease } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Card, CardTitle } from "@/components/ui/card";
import { ErrorMessage } from "@/components/ui/states";
import { formatWindow, releaseTone, statusName } from "./releaseModel";
import { t } from "@/i18n/i18n";

/** The release a change goes out with. Nothing when it isn't in one. */
export function WorkItemRelease({ workItemId }: { workItemId: string }) {
  const found = useWorkItemRelease(workItemId);
  const release = found.data?.release;
  if (!found.isError && !release) return null;
  return (
    <Card className="grid gap-2">
      <CardTitle>{t("Release")}</CardTitle>
      {release ? (
        <p className="text-sm">
          <Link to="/releases/$id" params={{ id: release.id }} className="text-primary underline-offset-4 hover:underline">
            {release.name}
          </Link>{" "}
          <Badge tone={releaseTone(release.status)}>{statusName(release.status)}</Badge>
          <span className="block text-muted-foreground">{formatWindow(release)}</span>
        </p>
      ) : (
        <ErrorMessage onRetry={() => void found.refetch()}>{found.error?.message}</ErrorMessage>
      )}
    </Card>
  );
}

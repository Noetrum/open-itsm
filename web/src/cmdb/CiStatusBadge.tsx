import { Badge } from "@/components/ui/badge";
import { ciStatusName } from "@/workItems/fieldCatalog";
import { ciStatusTone } from "@/workItems/tones";

export function CiStatusBadge({ status }: { status: string }) {
  return <Badge tone={ciStatusTone(status)}>{ciStatusName(status)}</Badge>;
}

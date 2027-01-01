import { Badge } from "@/components/ui/badge";
import { priorityTone, severityTone, statusTone } from "./tones";
import { shipped, t } from "@/i18n/i18n";

export function StatusBadge({ label, stateCategory }: { label: string; stateCategory: string }) {
  return <Badge tone={statusTone(stateCategory)}>{shipped(label)}</Badge>;
}

export function PriorityBadge({ priority }: { priority: number }) {
  return (
    <Badge tone={priorityTone(priority)} title={t("Priority {number}", { number: priority })}>
      P{priority}
    </Badge>
  );
}

export function SeverityBadge({ severity, label }: { severity: number; label: string }) {
  return <Badge tone={severityTone(severity)}>{label}</Badge>;
}

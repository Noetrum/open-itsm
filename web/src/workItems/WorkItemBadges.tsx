import { Badge } from "@/components/ui/badge";
import { priorityTone, severityTone, statusTone } from "./tones";

export function StatusBadge({ label, stateCategory }: { label: string; stateCategory: string }) {
  return <Badge tone={statusTone(stateCategory)}>{label}</Badge>;
}

export function PriorityBadge({ priority }: { priority: number }) {
  return (
    <Badge tone={priorityTone(priority)} title={`Priority ${priority}`}>
      P{priority}
    </Badge>
  );
}

export function SeverityBadge({ severity, label }: { severity: number; label: string }) {
  return <Badge tone={severityTone(severity)}>{label}</Badge>;
}

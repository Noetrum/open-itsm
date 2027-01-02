import { refusal } from "@/i18n/refusals/refusals";
import { actionKinds } from "./actionModel";
import { useState } from "react";
import type { Schemas } from "@/api/client";
import type { AutomationRuleRequest } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { sampleRecord, scheduleTrigger, triggerOptions } from "./ruleModel";
import { t } from "@/i18n/i18n";

type TestRequest = Schemas["AutomationTestRequest"];
type TestResponse = Schemas["AutomationTestResponse"];

interface Props {
  draft: AutomationRuleRequest | undefined;
  initialStatus: string | undefined;
  testing: boolean;
  result: TestResponse | undefined;
  error: string | undefined;
  onTest: (request: TestRequest) => void;
}

/**
 * Tries the draft rule against a sample record typed here, never a real item: testing needs no access
 * to ticket data and changes nothing.
 */
export function RuleTester({ draft, initialStatus, testing, result, error, onTest }: Props) {
  const [record, setRecord] = useState(() => sampleRecord(draft?.typeKey ?? "incident", initialStatus));
  // Scheduled rules are tried as if an update brought the item into their filter.
  const [eventType, setEventType] = useState<string>(draft?.triggers[0] && draft.triggers[0] !== scheduleTrigger ? draft.triggers[0] : "workitem.updated");
  const [changedFields, setChangedFields] = useState("");
  const [toStatus, setToStatus] = useState("");
  const [recordError, setRecordError] = useState<string>();

  const run = () => {
    let parsed: unknown;
    try {
      parsed = JSON.parse(record);
    } catch {
      parsed = undefined;
    }
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
      setRecordError(t("The sample record must be a JSON object."));
      return;
    }
    setRecordError(undefined);
    if (draft === undefined) return;
    onTest({
      record: parsed as Schemas["JsonObject"],
      eventType,
      changedFields: changedFields
        .split(",")
        .map((f) => f.trim())
        .filter((f) => f !== ""),
      toStatus: toStatus.trim() === "" ? null : toStatus.trim(),
      draft,
    });
  };

  return (
    <Card className="grid gap-4">
      <CardTitle>{t("Test with a sample")}</CardTitle>
      <div className="grid gap-1.5">
        <Label htmlFor="test-record">{t("Sample record")}</Label>
        <Textarea id="test-record" className="min-h-40 font-mono text-xs" value={record} onChange={(e) => setRecord(e.target.value)} />
      </div>
      <div className="grid gap-4 sm:grid-cols-3">
        <div className="grid gap-1.5">
          <Label htmlFor="test-event">{t("Event")}</Label>
          <Select id="test-event" value={eventType} onChange={(e) => setEventType(e.target.value)}>
            {triggerOptions.map((t) => (
              <option key={t.key} value={t.key}>
                {t.label}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="test-changed">{t("Changed fields")}</Label>
          <Input id="test-changed" value={changedFields} onChange={(e) => setChangedFields(e.target.value)} placeholder="priority, status" />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="test-to-status">{t("New status")}</Label>
          <Input id="test-to-status" value={toStatus} onChange={(e) => setToStatus(e.target.value)} />
        </div>
      </div>
      <div className="flex items-center gap-3">
        <Button variant="outline" onClick={run} disabled={testing || draft === undefined}>
          {testing ? t("Testing…") : t("Test rule")}
        </Button>
        {draft === undefined && <span className="text-xs text-muted-foreground">{t("Complete the rule to test it.")}</span>}
      </div>
      {(recordError ?? error) && (
        <p role="alert" className="text-sm text-destructive">
          {recordError ?? error}
        </p>
      )}
      {result && (
        <div className="grid gap-2 text-sm" aria-live="polite">
          <p className="font-medium">{result.matched ? t("The rule matches.") : t("The rule doesn't match.")}</p>
          {result.actions.length > 0 && (
            <ol className="list-decimal pl-5">
              {result.actions.map((action, i) => (
                <li key={i}>
                  {actionKinds.find((k) => k.kind === action.kind)?.label ?? action.kind}: <code className="text-xs">{JSON.stringify(action.effect)}</code>
                </li>
              ))}
            </ol>
          )}
          {result.errors.map((message, i) => (
            <p key={i} className="text-destructive">
              {refusal(message)}
            </p>
          ))}
        </div>
      )}
    </Card>
  );
}

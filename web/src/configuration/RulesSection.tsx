import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useCan } from "@/access/useCan";
import type { ResolvedType } from "@/api/client";
import { useDeleteRule, useOwnRules, useRule, useSaveRule } from "@/api/configuration";
import { fieldErrors } from "@/api/problems";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";
import { describeRule, ruleKindLabel, switchOff, type Rule } from "./ruleModel";
import { saveError } from "./saveError";
import { TypeRuleForm } from "./TypeRuleForm";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { shipped, t } from "@/i18n/i18n";

/** What's open: a new rule, one of the type's own, or an override of an inherited one. */
type Editing = { mode: "new" } | { mode: "own"; rule: Rule } | { mode: "override"; rule: Rule };

function Editor({ type, editing, onClose }: { type: ResolvedType; editing: Editing; onClose: () => void }) {
  const save = useSaveRule(type.key);
  const existing = useRule(type.key, editing.mode === "own" ? editing.rule.ruleKey : null);
  const general = saveError(save.error, "rule");
  const loading = editing.mode === "own" && existing.isPending;
  if (loading) return <Loading />;
  if (existing.isError) {
    return (
      <ErrorMessage onRetry={() => void existing.refetch()}>{existing.error.message}</ErrorMessage>
    );
  }
  const title = editing.mode === "new" ? t("New rule") : editing.mode === "own" ? t("Edit rule") : t("Override for {type}", { type: shipped(type.name) });
  // From the same read as the ETag, so what's edited is what the ETag stands for.
  const initial = editing.mode === "new" ? undefined : existing.data ? { ...editing.rule, ...existing.data.rule } : editing.rule;
  return (
    <Card className="grid gap-4">
      <h3 className="font-semibold">{title}</h3>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      <TypeRuleForm
        key={existing.data?.etag ?? "new"}
        type={type}
        initial={initial}
        submitting={save.isPending}
        serverErrors={fieldErrors(save.error)}
        onSubmit={(rule) => save.mutate({ rule, existing: existing.data && { etag: existing.data.etag } }, { onSuccess: onClose })}
        onCancel={onClose}
      />
    </Card>
  );
}

/** The rules in effect on a type. Its own can be changed; inherited ones can be overridden or switched off for it. */
export function RulesSection({ type }: { type: ResolvedType }) {
  const [editing, setEditing] = useState<Editing>();
  const typeName = useTypeName();
  const canManage = useCan("rules.manage");
  const own = useOwnRules(type.key, { enabled: canManage });
  const save = useSaveRule(type.key);
  const remove = useDeleteRule(type.key);
  const off = (own.data ?? []).filter((r) => r.isDisabled);
  const error = own.error ?? save.error ?? remove.error;
  const busy = save.isPending || remove.isPending;

  const start = (next: Editing) => {
    save.reset();
    remove.reset();
    setEditing(next);
  };

  return (
    <div className="grid gap-3">
      <div className="flex items-center justify-between gap-4">
        <CardTitle>
          {t("Rules")} <HelpLink topic="rules" />
        </CardTitle>
        {canManage && !editing && (
          <Button size="sm" onClick={() => start({ mode: "new" })}>
            {t("Add rule")}
          </Button>
        )}
      </div>
      {error && !editing && (
        <p role="alert" className="text-sm text-destructive">
          {error.message}
        </p>
      )}
      {editing && <Editor type={type} editing={editing} onClose={() => setEditing(undefined)} />}
      {type.rules.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No rules.")}</p>
      ) : (
        <Table aria-label={t("Rules")}>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Rule")}</TableHead>
              <TableHead>{t("What it does")}</TableHead>
              <TableHead>{t("Order|sequence")}</TableHead>
              <TableHead>{t("From|origin")}</TableHead>
              {canManage && (
                <TableHead>
                  <span className="sr-only">{t("Actions")}</span>
                </TableHead>
              )}
            </TableRow>
          </TableHeader>
          <TableBody>
            {type.rules.map((rule) => {
              const isOwn = rule.declaredOn === type.key;
              return (
                <TableRow key={rule.ruleKey}>
                  <TableCell className="font-mono text-xs">{rule.ruleKey}</TableCell>
                  <TableCell>
                    <div className="font-medium">{ruleKindLabel(rule.kind)}</div>
                    <div className="text-muted-foreground">
                      {describeRule(rule, type)}
                      {rule.condition && rule.kind !== "Validation" && t(", with conditions")}
                    </div>
                  </TableCell>
                  <TableCell>{rule.priority}</TableCell>
                  <TableCell>
                    {isOwn ? (
                      <Badge tone="accent">{t("This type")}</Badge>
                    ) : (
                      <Link to="/types/$key" params={{ key: rule.declaredOn }} className="underline underline-offset-4">
                        {typeName(rule.declaredOn)}
                      </Link>
                    )}
                  </TableCell>
                  {canManage && (
                    <TableCell className="text-right whitespace-nowrap">
                      <Button size="sm" variant="ghost" disabled={busy || editing !== undefined} aria-label={isOwn ? t("Edit {label}", { label: rule.ruleKey }) : t("Override {ruleKey}", { ruleKey: rule.ruleKey })} onClick={() => start({ mode: isOwn ? "own" : "override", rule })}>
                        {isOwn ? t("Edit") : t("Override")}
                      </Button>
                      {isOwn ? (
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={busy || editing !== undefined}
                          aria-label={t("Delete {ruleKey}", { ruleKey: rule.ruleKey })}
                          onClick={async () => {
                            save.reset();
                            if (await confirmAction({ title: t("Delete the rule '{ruleKey}'?", { ruleKey: rule.ruleKey }), description: t("If it replaced an inherited rule, that one applies again."), action: t("Delete rule") })) remove.mutate(rule.ruleKey);
                          }}
                        >
                          {t("Delete")}
                        </Button>
                      ) : (
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={busy || editing !== undefined}
                          aria-label={t("Switch off {ruleKey}", { ruleKey: rule.ruleKey })}
                          onClick={() => {
                            remove.reset();
                            save.mutate({ rule: switchOff(rule) });
                          }}
                        >
                          {t("Switch off")}
                        </Button>
                      )}
                    </TableCell>
                  )}
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
      {off.length > 0 && (
        <div className="grid gap-1.5 text-sm">
          <h3 className="font-medium">{t("Switched off for this type and the ones derived from it")}</h3>
          <ul className="grid gap-1">
            {off.map((rule) => (
              <li key={rule.ruleKey} className="flex items-center gap-2">
                <code className="text-xs">{rule.ruleKey}</code>
                <span className="text-muted-foreground">{ruleKindLabel(rule.kind)}</span>
                <Button
                  size="sm"
                  variant="ghost"
                  disabled={busy || editing !== undefined}
                  aria-label={t("Switch on {ruleKey}", { ruleKey: rule.ruleKey })}
                  onClick={() => {
                    save.reset();
                    remove.mutate(rule.ruleKey);
                  }}
                >
                  {t("Switch on")}
                </Button>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

import { useNavigate } from "@tanstack/react-router";
import { useId, useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useRenameValueList, type ValueList } from "@/api/configuration";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { isKey, keyRule } from "./keys";
import { saveError } from "./saveError";
import { t } from "@/i18n/i18n";

/** Changes a list's key. Fields and lifecycles that use it follow; records hold the values' keys, so they don't change. */
export function RenameListForm({ list, etag, onClose }: { list: ValueList; etag: string | undefined; onClose: () => void }) {
  const id = useId();
  const navigate = useNavigate();
  const rename = useRenameValueList();
  const [key, setKey] = useState(list.key);
  const [attempted, setAttempted] = useState(false);
  const message = attempted && !isKey(key) ? keyRule : fieldErrors(rename.error).key;
  const general = saveError(rename.error, "list");

  return (
    <Card>
      <form
        className="grid gap-3"
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          setAttempted(true);
          if (isKey(key)) rename.mutate({ key: list.key, newKey: key, etag }, { onSuccess: (renamed) => void navigate({ to: "/lists/$key", params: { key: renamed.key }, replace: true }) });
        }}
      >
        <CardTitle>{t("Change the key")}</CardTitle>
        <p className="text-sm text-muted-foreground">
          {t("Fields and lifecycles that use this list move with it, and records don't change. Integrations and configuration packages that name the old key have to be updated. Save other changes to the list first.")}
        </p>
        <FormRow id={`${id}-key`} label={t("New key")} required message={message}>
          <Input id={`${id}-key`} className="font-mono" value={key} {...invalidProps(`${id}-key`, message)} onChange={(e) => setKey(e.target.value)} />
        </FormRow>
        {general && (
          <p role="alert" className="text-sm text-destructive">
            {general}
          </p>
        )}
        <div className="flex gap-2">
          <Button type="submit" disabled={rename.isPending || key === list.key}>
            {rename.isPending ? t("Changing…") : t("Change key")}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            {t("Cancel")}
          </Button>
        </div>
      </form>
    </Card>
  );
}

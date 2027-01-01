import { Download, Lock, Paperclip } from "lucide-react";
import { useRef, useState } from "react";
import type { Schemas } from "@/api/client";
import { downloadWorkItemAttachment, useAddWorkItemAttachments, useRemoveWorkItemAttachment, useWorkItemAttachments, type WorkItemAttachment } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { RelativeTime } from "@/lib/RelativeTime";
import { saveBlob } from "@/lib/saveBlob";
import { formatFileSize } from "./fileSize";
import { t } from "@/i18n/i18n";

interface WorkItemAttachmentsProps {
  workItemId: string;
  /** Only shape the UI; the server checks both again. */
  canAttach: boolean;
  canAttachInternal: boolean;
}

/** Files on a work item. Like notes, those added by staff start as internal, so nothing reaches the requester by accident. */
export function WorkItemAttachments({ workItemId, canAttach, canAttachInternal }: WorkItemAttachmentsProps) {
  const files = useWorkItemAttachments(workItemId);
  const add = useAddWorkItemAttachments(workItemId);
  const remove = useRemoveWorkItemAttachment(workItemId);
  const picker = useRef<HTMLInputElement>(null);
  const [chosen, setChosen] = useState<Schemas["NoteVisibility"]>("Internal");
  const visibility = canAttachInternal ? chosen : "Public";
  const [downloading, setDownloading] = useState<string | null>(null);
  const [downloadError, setDownloadError] = useState<string | null>(null);

  const download = (file: WorkItemAttachment) => {
    setDownloading(file.id);
    setDownloadError(null);
    downloadWorkItemAttachment(workItemId, file.id)
      .then((blob) => saveBlob(blob, file.fileName))
      .catch((e: unknown) => setDownloadError(e instanceof Error ? e.message : t("The download failed.")))
      .finally(() => setDownloading(null));
  };

  const error = add.error?.message ?? remove.error?.message ?? downloadError;

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold">{t("Files")}</h2>
        {canAttach && (
          <div className="flex flex-wrap items-center gap-2">
            {canAttachInternal && (
              <>
                <Label htmlFor={`file-visibility-${workItemId}`} className="sr-only">
                  {t("Who can see new files")}
                </Label>
                <Select id={`file-visibility-${workItemId}`} className="w-auto" value={chosen} onChange={(e) => setChosen(e.target.value === "Public" ? "Public" : "Internal")}>
                  <option value="Internal">{t("Internal")}</option>
                  <option value="Public">{t("Public (requester sees it)")}</option>
                </Select>
              </>
            )}
            <input
              ref={picker}
              type="file"
              multiple
              hidden
              data-testid="file-picker"
              onChange={(e) => {
                const picked = [...(e.target.files ?? [])];
                // Cleared so that picking the same file again, after a mistake, counts as a change.
                e.target.value = "";
                if (picked.length > 0) add.mutate({ files: picked, visibility });
              }}
            />
            <Button size="sm" variant="outline" disabled={add.isPending} onClick={() => picker.current?.click()}>
              <Paperclip aria-hidden="true" />
              {add.isPending ? t("Adding…") : t("Add files")}
            </Button>
          </div>
        )}
      </div>
      {files.isError ? (
        <ErrorMessage onRetry={() => void files.refetch()}>{files.error.message}</ErrorMessage>
      ) : files.isPending ? (
        <Loading />
      ) : files.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("None.")}</p>
      ) : (
        <ul className="grid gap-2">
          {files.data.map((file) => (
            <li key={file.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
              <Button size="sm" variant="ghost" className="h-auto min-w-0 whitespace-normal text-left" aria-label={t("Download {name}", { name: file.fileName })} disabled={downloading === file.id} onClick={() => download(file)}>
                <Download aria-hidden="true" />
                <span className="min-w-0 break-all">{file.fileName}</span>
              </Button>
              {file.visibility !== "Public" && (
                <span className="inline-flex items-center gap-1 text-xs text-muted-foreground">
                  <Lock aria-hidden="true" className="size-3" />
                  {t("Internal")}
                </span>
              )}
              <span className="text-xs text-muted-foreground">
                {formatFileSize(file.size)} · {file.uploadedBy.displayName} · <RelativeTime iso={file.createdAt} />
              </span>
              {file.canRemove && (
                <Button
                  size="sm"
                  variant="ghost"
                  className="ml-auto"
                  aria-label={t("Remove {name}", { name: file.fileName })}
                  disabled={remove.isPending}
                  onClick={async () => {
                    if (await confirmAction({ title: t("Remove {name}?", { name: file.fileName }), description: t("The file is deleted for everyone and can't be brought back."), action: t("Remove file") })) remove.mutate(file.id);
                  }}
                >
                  {t("Remove")}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {error && <ErrorMessage>{error}</ErrorMessage>}
    </Card>
  );
}

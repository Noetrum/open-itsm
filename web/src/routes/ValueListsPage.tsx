import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useValueLists } from "@/api/catalog";
import { useDeleteValueList, useSaveValueList, useValueList, type ValueList } from "@/api/configuration";
import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { RenameListForm } from "@/configuration/RenameListForm";
import { saveError } from "@/configuration/saveError";
import { ValueListForm } from "@/configuration/ValueListForm";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";

const linkButton = buttonVariants();

export function ValueListsPage() {
  const lists = useValueLists();
  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>
            Value lists <HelpLink topic="valueLists" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">The choices behind categories, resolution codes, statuses and your own choice fields.</p>
        </div>
        <Link to="/lists/new" className={linkButton}>
          New list
        </Link>
      </div>
      {lists.isPending ? (
        <Loading />
      ) : lists.isError ? (
        <ErrorMessage onRetry={() => void lists.refetch()}>{lists.error.message}</ErrorMessage>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>List</TableHead>
              <TableHead>Description</TableHead>
              <TableHead>Values</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {[...lists.data]
              .sort((a, b) => a.name.localeCompare(b.name))
              .map((list) => (
                <TableRow key={list.key}>
                  <TableCell>
                    <Link to="/lists/$key" params={{ key: list.key }} className="font-medium underline-offset-4 hover:underline">
                      {list.name}
                    </Link>
                    <div className="font-mono text-xs text-muted-foreground">{list.key}</div>
                  </TableCell>
                  <TableCell>{list.description ?? "—"}</TableCell>
                  <TableCell>{list.valueCount}</TableCell>
                </TableRow>
              ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

function BuiltInValues({ list }: { list: ValueList }) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Label</TableHead>
          <TableHead>Key</TableHead>
          <TableHead>State</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {list.values.map((v) => (
          <TableRow key={v.key}>
            <TableCell>{v.label}</TableCell>
            <TableCell className="font-mono text-xs">{v.key}</TableCell>
            <TableCell>{v.stateCategory ?? "—"}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}

function Editor({ existing, parent }: { existing?: { list: ValueList; etag: string | undefined }; parent?: ValueList }) {
  const navigate = useNavigate();
  const save = useSaveValueList();
  const remove = useDeleteValueList();
  const [renaming, setRenaming] = useState(false);
  const general = saveError(save.error, "list") ?? saveError(remove.error, "list");
  const list = existing?.list;

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <PageTitle>
          {list ? list.name : "New value list"}
          {list?.isCore && <Badge>Built in</Badge>}
        </PageTitle>
        <div className="flex flex-wrap gap-2">
          {list && !list.isCore && !renaming && (
            <Button variant="outline" onClick={() => setRenaming(true)}>
              Change key
            </Button>
          )}
          {list && !list.isCore && list.usedBy.length === 0 && (
            <Button
              variant="destructive-outline"
              disabled={remove.isPending}
              onClick={async () => {
                if (!(await confirmAction({ title: `Delete the list '${list.name}' and its values?`, action: "Delete list" }))) return;
                remove.mutate({ key: list.key, etag: existing?.etag }, { onSuccess: () => void navigate({ to: "/lists" }) });
              }}
            >
              Delete
            </Button>
          )}
        </div>
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      {list && list.usedBy.length > 0 && <p className="text-sm text-muted-foreground">Used by: {list.usedBy.join(", ")}. A list in use can&apos;t be deleted.</p>}
      {list && renaming && <RenameListForm list={list} etag={existing?.etag} onClose={() => setRenaming(false)} />}
      {list?.isCore ? (
        <>
          <p className="text-sm text-muted-foreground">This list comes with Noetrum and can&apos;t be changed. For different statuses, create your own list and use it in a type&apos;s lifecycle.</p>
          <BuiltInValues list={list} />
        </>
      ) : (
        <Card>
          <ValueListForm
            // A saved or reloaded list starts from its current values.
            key={existing?.etag ?? "new"}
            existing={list}
            parent={parent}
            submitting={save.isPending}
            serverErrors={fieldErrors(save.error)}
            onSubmit={(key, request) =>
              save.mutate(
                { key, list: request, existing: existing && { etag: existing.etag } },
                { onSuccess: (saved) => void (existing === undefined && navigate({ to: "/lists/$key", params: { key: saved.key } })) },
              )
            }
          />
        </Card>
      )}
    </section>
  );
}

export function NewValueListPage() {
  return <Editor />;
}

export function ValueListPage({ listKey }: { listKey: string }) {
  const list = useValueList(listKey);
  const parentKey = list.data?.list.parentListKey ?? null;
  const parent = useValueList(parentKey);
  const failed = list.error ?? parent.error;
  if (failed) {
    return (
      <p role="alert" className="text-destructive">
        {failed.message}
      </p>
    );
  }
  if (list.data === undefined || (parentKey !== null && parent.data === undefined)) return <Loading />;
  return <Editor existing={list.data} parent={parent.data?.list} />;
}

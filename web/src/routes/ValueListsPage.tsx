import { Link, useNavigate } from "@tanstack/react-router";
import { fieldErrors } from "@/api/problems";
import { useValueLists } from "@/api/catalog";
import { useDeleteValueList, useSaveValueList, useValueList, type ValueList } from "@/api/configuration";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { saveError } from "@/configuration/saveError";
import { ValueListForm } from "@/configuration/ValueListForm";
import { HelpLink } from "@/help/HelpLink";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";

export function ValueListsPage() {
  const lists = useValueLists();
  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <h1 className="text-xl font-semibold">
            Value lists <HelpLink topic="valueLists" />
          </h1>
          <p className="text-sm text-muted-foreground">The choices behind categories, resolution codes, statuses and your own choice fields.</p>
        </div>
        <Link to="/lists/new" className={linkButton}>
          New list
        </Link>
      </div>
      {lists.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : lists.isError ? (
        <p role="alert" className="text-destructive">
          {lists.error.message}
        </p>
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
  const general = saveError(save.error, "list") ?? saveError(remove.error, "list");
  const list = existing?.list;

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <h1 className="flex items-center gap-2 text-xl font-semibold">
          {list ? list.name : "New value list"}
          {list?.isCore && <Badge>Built in</Badge>}
        </h1>
        {list && !list.isCore && list.usedBy.length === 0 && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete the list '${list.name}' and its values?`)) return;
              remove.mutate({ key: list.key, etag: existing?.etag }, { onSuccess: () => void navigate({ to: "/lists" }) });
            }}
          >
            Delete
          </Button>
        )}
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      {save.isSuccess && <p role="status" className="text-sm text-muted-foreground">Saved.</p>}
      {list && list.usedBy.length > 0 && <p className="text-sm text-muted-foreground">Used by: {list.usedBy.join(", ")}. A list in use can&apos;t be deleted.</p>}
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
  if (list.data === undefined || (parentKey !== null && parent.data === undefined)) return <p role="status" className="text-muted-foreground">Loading…</p>;
  return <Editor existing={list.data} parent={parent.data?.list} />;
}

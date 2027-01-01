import { useId, useState } from "react";
import type { Schemas } from "@/api/client";
import { useMyPerson, useType } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { creatableTypes } from "@/workItems/creatableTypes";
import {
  canEdit,
  condition,
  filterMaxLength,
  fromFilter,
  group,
  incompleteCondition,
  operatorLabel,
  operatorsFor,
  replaceNode,
  toFilter,
  toLogic,
  withOperator,
  type Combinator,
  type ConditionNode,
  type FilterNode,
  type GroupNode,
  type SearchModel,
  type SearchOperator,
} from "./filterModel";
import { FilterValueInput } from "./FilterValueInput";
import { ciSearchFields, searchFields, type SearchFamily, type SearchField } from "./searchFields";
import { ErrorMessage } from "@/components/ui/states";
import { shipped, t } from "@/i18n/i18n";

/** Deeper nesting is hard to read on screen; JSON allows more. */
const maxDepth = 4;

interface NodeProps {
  fields: readonly SearchField[];
  loading: boolean;
  /** Names the outermost group. */
  title: string;
  /** Where the node is, such as "2.1", so each control has its own name. */
  position: string;
  onReplace: (id: number, next: FilterNode | null) => void;
}

function RemoveButton({ label, onClick }: { label: string; onClick: () => void }) {
  return (
    <Button variant="ghost" size="sm" aria-label={label} onClick={onClick}>
      {t("Remove")}
    </Button>
  );
}

function FieldOptions({ fields }: { fields: readonly SearchField[] }) {
  return [...new Set(fields.map((f) => f.section))].map((section) => (
    <optgroup key={section} label={section}>
      {fields
        .filter((f) => f.section === section)
        .map((f) => (
          <option key={f.path} value={f.path}>
            {f.label}
          </option>
        ))}
    </optgroup>
  ));
}

const me = "me";

function ConditionRow({ node, fields, loading, position, onReplace }: NodeProps & { node: ConditionNode }) {
  const id = useId();
  const meId = useMyPerson().data?.id;
  const field = fields.find((f) => f.path === node.path);
  const name = t("Condition {position}", { position });
  if (!canEdit(field, node)) return <KeptRow json={toLogic(node) ?? { var: node.path }} loading={loading} position={position} onRemove={() => onReplace(node.id, null)} />;

  // "Is me" is shorthand for being the signed-in person, whose id is what's stored.
  const isMe = field.kind === "person" && node.operator === "==" && meId !== undefined && node.value === meId;
  const chooseField = (path: string) => {
    const next = fields.find((f) => f.path === path);
    if (next) onReplace(node.id, { ...withOperator(condition(path, "=="), operatorsFor(next)[0]), id: node.id });
  };
  const chooseOperator = (operator: string) => {
    if (operator === me) onReplace(node.id, { ...node, operator: "==", value: meId });
    else onReplace(node.id, withOperator(isMe ? { ...node, value: undefined } : node, operator as SearchOperator));
  };
  return (
    <div className="grid items-start gap-2 sm:grid-cols-[13rem_11rem_1fr_auto]">
      <Select aria-label={t("{name} field", { name })} value={node.path} onChange={(e) => chooseField(e.target.value)}>
        <FieldOptions fields={fields} />
      </Select>
      <Select aria-label={t("{name} operator", { name })} value={isMe ? me : node.operator} onChange={(e) => chooseOperator(e.target.value)}>
        {field.kind === "person" && meId !== undefined && <option value={me}>{t("is me")}</option>}
        {operatorsFor(field).map((operator) => (
          <option key={operator} value={operator}>
            {operatorLabel(operator, field.kind)}
          </option>
        ))}
      </Select>
      <div className="min-w-0">
        {!isMe && <FilterValueInput field={field} node={node} id={id} label={t("{name} value", { name })} onChange={(value) => onReplace(node.id, { ...node, value })} />}
      </div>
      <RemoveButton label={t("Remove condition {position}", { position })} onClick={() => onReplace(node.id, null)} />
    </div>
  );
}

/** A condition without controls: another type's field, or JSON someone wrote. */
function KeptRow({ json, loading, position, onRemove }: { json: unknown; loading: boolean; position: string; onRemove: () => void }) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-2">
      <div className="grid min-w-0 gap-1">
        <code className="py-1 font-mono text-xs break-all">{JSON.stringify(json)}</code>
        <span className="text-xs text-muted-foreground">{loading ? t("Loading fields…") : t("Not a field or test the builder knows for this type. It still applies; edit it as JSON.")}</span>
      </div>
      <RemoveButton label={t("Remove condition {position}", { position })} onClick={onRemove} />
    </div>
  );
}

function GroupEditor({ node, depth, ...props }: NodeProps & { node: GroupNode; depth: number }) {
  const { fields, position, onReplace } = props;
  const name = position === "" ? props.title : t("Group {position}", { position });
  const at = (index: number) => (position === "" ? String(index + 1) : `${position}.${index + 1}`);
  const add = (child: FilterNode) => onReplace(node.id, { ...node, children: [...node.children, child] });
  const newCondition = () => condition(fields[0].path, operatorsFor(fields[0])[0]);
  return (
    <div role="group" aria-label={name} className={depth === 0 ? "grid gap-2" : "grid gap-2 rounded-md border-l-4 border-primary/40 bg-muted/60 p-3"}>
      <div className="flex flex-wrap items-center gap-2">
        <span>{t("Match")}</span>
        <Select aria-label={t("{name} matches", { name })} className="w-auto" value={node.combinator} onChange={(e) => onReplace(node.id, { ...node, combinator: e.target.value as Combinator })}>
          <option value="and">{t("all of these (and)")}</option>
          <option value="or">{t("any of these (or)")}</option>
        </Select>
        {depth > 0 && <RemoveButton label={t("Remove group {position}", { position })} onClick={() => onReplace(node.id, null)} />}
      </div>
      {node.children.length === 0 && <p className="text-muted-foreground">{depth === 0 ? t("No conditions yet, so everything matches.") : t("An empty group is ignored.")}</p>}
      {node.children.map((child, index) => (
        <div key={child.id} className="grid gap-2">
          {index > 0 && <span className="text-xs font-semibold text-muted-foreground uppercase">{node.combinator === "and" ? t("and") : t("or")}</span>}
          {child.kind === "group" ? (
            <GroupEditor {...props} node={child} depth={depth + 1} position={at(index)} />
          ) : child.kind === "condition" ? (
            <ConditionRow {...props} node={child} position={at(index)} />
          ) : (
            <KeptRow json={child.json} loading={false} position={at(index)} onRemove={() => onReplace(child.id, null)} />
          )}
        </div>
      ))}
      <div className="flex flex-wrap gap-2">
        <Button variant="outline" size="sm" aria-label={position === "" ? undefined : t("Add condition to group {position}", { position })} onClick={() => add(newCondition())}>
          {t("Add condition")}
        </Button>
        {depth < maxDepth && (
          <Button variant="outline" size="sm" aria-label={position === "" ? undefined : t("Add group to group {position}", { position })} onClick={() => add(group(node.combinator === "and" ? "or" : "and", [newCondition()]))}>
            {t("Add group")}
          </Button>
        )}
      </div>
    </div>
  );
}

function parse(text: string): { filter: unknown } | { error: string } {
  try {
    return { filter: JSON.parse(text) as unknown };
  } catch {
    return { error: t("That isn't valid JSON yet.") };
  }
}

export type FilterResult = { filter: string } | { error: string };

interface FilterEditorProps {
  /** The filter to start from, as JSON Logic text. Re-key the editor to load another. */
  initial: string;
  types: readonly Schemas["TypeSummaryDto"][];
  /** Names the whole filter, such as "Search". */
  title: string;
  /** What is searched; work items by default. */
  family?: SearchFamily;
  /** Searches one type's items, chosen elsewhere, instead of offering a choice of types. */
  fixedType?: string;
  /** Leaves out fields the filter can't use where it runs. */
  allows?: (path: string) => boolean;
  /** Reports each change: the filter, or what still stops it being one. */
  onChange: (result: FilterResult) => void;
}

const typeLabels: Readonly<Record<SearchFamily, string>> = { WorkItem: t("Work item type"), ConfigurationItem: t("Configuration item type") };

const selectableTypes = (family: SearchFamily, types: FilterEditorProps["types"]) =>
  family === "WorkItem" ? creatableTypes(types) : types.filter((t) => t.family === family).sort((a, b) => a.name.localeCompare(b.name));

/** Edits a list's filter as conditions and nested and/or groups over any field of a type, or as JSON. */
export function FilterEditor({ initial, types, title, family = "WorkItem", fixedType, allows = () => true, onChange }: FilterEditorProps) {
  const id = useId();
  // With a fixed type, a condition on the type is just another condition.
  const selectable = fixedType === undefined ? types : [];
  const [model, setModel] = useState<SearchModel>(() => {
    const parsed = parse(initial);
    return fromFilter("error" in parsed ? true : parsed.filter, selectable);
  });
  // Set while editing as JSON.
  const [text, setText] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const typeKey = fixedType ?? model.typeKey;
  const type = useType(typeKey);
  const chosen = typeKey === "" ? undefined : type.data;
  const fields = (family === "WorkItem" ? searchFields(chosen) : ciSearchFields(chosen)).filter((f) => allows(f.path));
  const parsed = text === null ? null : parse(text);
  const examples = family === "WorkItem" ? t("status or category") : t("status or name");

  /** Says which condition still needs a value, if one does. */
  const unfinished = (root: GroupNode): string | null => {
    const waiting = incompleteCondition(root);
    return waiting ? t("{field} needs a value. Fill it in or remove the condition.", { field: fields.find((f) => f.path === waiting.path)?.label ?? waiting.path }) : null;
  };

  const report = (filter: unknown) => {
    const json = JSON.stringify(filter);
    onChange(json.length > filterMaxLength ? { error: t("This filter is too long ({length} of {max} characters). Remove some conditions.", { length: json.length, max: filterMaxLength }) } : { filter: json });
  };
  const change = (next: SearchModel) => {
    setProblem(null);
    setModel(next);
    const waiting = unfinished(next.root);
    if (waiting === null) report(toFilter(next, selectable));
    else onChange({ error: waiting });
  };
  const changeText = (next: string) => {
    setText(next);
    const result = parse(next);
    if ("error" in result) onChange(result);
    else report(result.filter);
  };
  const replace = (nodeId: number, next: FilterNode | null) =>
    change({ ...model, root: nodeId === model.root.id && next?.kind === "group" ? next : replaceNode(model.root, nodeId, next) });

  return (
    <div className="grid gap-3 text-sm">
      {text === null ? (
        <>
          {fixedType === undefined && (
            <div className="grid w-64 gap-1.5">
              <Label htmlFor={`${id}-type`}>{typeLabels[family]}</Label>
              <Select id={`${id}-type`} value={model.typeKey} onChange={(e) => change({ ...model, typeKey: e.target.value })}>
                <option value="">{t("Any type (shared fields only)")}</option>
                {selectableTypes(family, types).map((t) => (
                  <option key={t.key} value={t.key}>
                    {shipped(t.name)}
                  </option>
                ))}
              </Select>
            </div>
          )}
          {type.isError && (
            <ErrorMessage onRetry={() => void type.refetch()}>{type.error.message}</ErrorMessage>
          )}
          <GroupEditor node={model.root} depth={0} position="" title={title} fields={fields} loading={typeKey !== "" && type.isPending} onReplace={replace} />
        </>
      ) : (
        <div className="grid gap-1.5">
          <label htmlFor={`${id}-json`}>{t("{title} as JSON Logic", { title })}</label>
          <Textarea id={`${id}-json`} aria-describedby={`${id}-hint`} className="min-h-40 font-mono" value={text} onChange={(e) => changeText(e.target.value)} />
          <p id={`${id}-hint`} className="text-xs text-muted-foreground">
            {t("Fields are named as in the API, such as {examples}. Use contains for text in any case, in for lists, and ago or fromNow for relative dates.", {
              examples: allows("ext.site") ? t("{examples}, or ext.site for a custom field", { examples }) : examples,
            })}
          </p>
        </div>
      )}
      {problem && (
        <p role="alert" className="text-destructive">
          {problem}
        </p>
      )}
      <div>
        {text === null ? (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              const waiting = unfinished(model.root);
              setProblem(waiting);
              if (waiting === null) setText(JSON.stringify(toFilter(model, selectable), null, 2));
            }}
          >
            {t("Edit as JSON")}
          </Button>
        ) : (
          <Button
            variant="ghost"
            size="sm"
            disabled={parsed !== null && "error" in parsed}
            onClick={() => {
              if (parsed === null || "error" in parsed) return;
              change(fromFilter(parsed.filter, selectable));
              setText(null);
            }}
          >
            {t("Use the builder")}
          </Button>
        )}
      </div>
    </div>
  );
}

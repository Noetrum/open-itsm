import { useId, useState } from "react";
import { useMyPerson, useType, useTypes } from "@/api/queries";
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
import { searchFields, type SearchField } from "./searchFields";

/** Deeper nesting is hard to read on screen; JSON allows more. */
const maxDepth = 4;

interface NodeProps {
  fields: readonly SearchField[];
  loading: boolean;
  /** Where the node is, such as "2.1", so each control has its own name. */
  position: string;
  onReplace: (id: number, next: FilterNode | null) => void;
}

function RemoveButton({ label, onClick }: { label: string; onClick: () => void }) {
  return (
    <Button variant="ghost" size="sm" aria-label={label} onClick={onClick}>
      Remove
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
  const name = `Condition ${position}`;
  if (!canEdit(field, node)) return <KeptRow json={toLogic(node) ?? { var: node.path }} loading={loading} name={name} onRemove={() => onReplace(node.id, null)} />;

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
      <Select aria-label={`${name} field`} value={node.path} onChange={(e) => chooseField(e.target.value)}>
        <FieldOptions fields={fields} />
      </Select>
      <Select aria-label={`${name} operator`} value={isMe ? me : node.operator} onChange={(e) => chooseOperator(e.target.value)}>
        {field.kind === "person" && meId !== undefined && <option value={me}>is me</option>}
        {operatorsFor(field).map((operator) => (
          <option key={operator} value={operator}>
            {operatorLabel(operator, field.kind)}
          </option>
        ))}
      </Select>
      <div className="min-w-0">
        {!isMe && <FilterValueInput field={field} node={node} id={id} label={`${name} value`} onChange={(value) => onReplace(node.id, { ...node, value })} />}
      </div>
      <RemoveButton label={`Remove condition ${position}`} onClick={() => onReplace(node.id, null)} />
    </div>
  );
}

/** A condition without controls: another type's field, or JSON someone wrote. */
function KeptRow({ json, loading, name, onRemove }: { json: unknown; loading: boolean; name: string; onRemove: () => void }) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-2">
      <div className="grid min-w-0 gap-1">
        <code className="py-1 font-mono text-xs break-all">{JSON.stringify(json)}</code>
        <span className="text-xs text-muted-foreground">{loading ? "Loading fields…" : "Not a field or test the builder knows for this type. It still applies; edit it as JSON."}</span>
      </div>
      <RemoveButton label={`Remove ${name.toLowerCase()}`} onClick={onRemove} />
    </div>
  );
}

function GroupEditor({ node, depth, ...props }: NodeProps & { node: GroupNode; depth: number }) {
  const { fields, position, onReplace } = props;
  const name = position === "" ? "Search" : `Group ${position}`;
  const at = (index: number) => (position === "" ? String(index + 1) : `${position}.${index + 1}`);
  const add = (child: FilterNode) => onReplace(node.id, { ...node, children: [...node.children, child] });
  const newCondition = () => condition(fields[0].path, operatorsFor(fields[0])[0]);
  return (
    <div role="group" aria-label={name} className={depth === 0 ? "grid gap-2" : "grid gap-2 rounded-md border-l-4 border-primary/40 bg-muted/60 p-3"}>
      <div className="flex flex-wrap items-center gap-2">
        <span>Match</span>
        <Select aria-label={`${name} matches`} className="w-auto" value={node.combinator} onChange={(e) => onReplace(node.id, { ...node, combinator: e.target.value as Combinator })}>
          <option value="and">all of these (and)</option>
          <option value="or">any of these (or)</option>
        </Select>
        {depth > 0 && <RemoveButton label={`Remove group ${position}`} onClick={() => onReplace(node.id, null)} />}
      </div>
      {node.children.length === 0 && <p className="text-muted-foreground">{depth === 0 ? "No conditions yet, so everything matches." : "An empty group is ignored."}</p>}
      {node.children.map((child, index) => (
        <div key={child.id} className="grid gap-2">
          {index > 0 && <span className="text-xs font-semibold text-muted-foreground uppercase">{node.combinator}</span>}
          {child.kind === "group" ? (
            <GroupEditor {...props} node={child} depth={depth + 1} position={at(index)} />
          ) : child.kind === "condition" ? (
            <ConditionRow {...props} node={child} position={at(index)} />
          ) : (
            <KeptRow json={child.json} loading={false} name={`Condition ${at(index)}`} onRemove={() => onReplace(child.id, null)} />
          )}
        </div>
      ))}
      <div className="flex flex-wrap gap-2">
        <Button variant="outline" size="sm" aria-label={position === "" ? undefined : `Add condition to group ${position}`} onClick={() => add(newCondition())}>
          Add condition
        </Button>
        {depth < maxDepth && (
          <Button variant="outline" size="sm" aria-label={position === "" ? undefined : `Add group to group ${position}`} onClick={() => add(group(node.combinator === "and" ? "or" : "and", [newCondition()]))}>
            Add group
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
    return { error: "That isn't valid JSON yet." };
  }
}

interface QueryBuilderProps {
  /** The filter to start from, as JSON Logic text. Re-key the builder to load another. */
  initial: string;
  onSearch: (filter: string) => void;
}

/**
 * Builds a work item search from conditions and nested and/or groups over any field of a type, or edits the same
 * search as JSON. Nothing runs until Search is pressed, so half-made conditions never empty the list.
 */
export function QueryBuilder({ initial, onSearch }: QueryBuilderProps) {
  const types = useTypes();
  if (types.isPending) return <p role="status">Loading fields…</p>;
  if (types.isError) {
    return (
      <p role="alert" className="text-destructive">
        {types.error.message}
      </p>
    );
  }
  return <LoadedBuilder initial={initial} types={types.data} onSearch={onSearch} />;
}

function LoadedBuilder({ initial, types, onSearch }: QueryBuilderProps & { types: NonNullable<ReturnType<typeof useTypes>["data"]> }) {
  const id = useId();
  const [model, setModel] = useState<SearchModel>(() => {
    const parsed = parse(initial);
    return fromFilter("error" in parsed ? true : parsed.filter, types);
  });
  // Set while editing as JSON.
  const [text, setText] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const type = useType(model.typeKey);
  const fields = searchFields(model.typeKey === "" ? undefined : type.data);
  const parsed = text === null ? null : parse(text);

  const change = (next: SearchModel) => {
    setProblem(null);
    setModel(next);
  };
  const replace = (nodeId: number, next: FilterNode | null) =>
    change({ ...model, root: nodeId === model.root.id && next?.kind === "group" ? next : replaceNode(model.root, nodeId, next) });

  /** Says which condition still needs a value, if one does. */
  const unfinished = (): string | null => {
    const waiting = incompleteCondition(model.root);
    return waiting ? `${fields.find((f) => f.path === waiting.path)?.label ?? waiting.path} needs a value. Fill it in or remove the condition.` : null;
  };

  const search = () => {
    if (parsed && "error" in parsed) return setProblem(parsed.error);
    const waiting = parsed === null ? unfinished() : null;
    if (waiting) return setProblem(waiting);
    const filter = JSON.stringify(parsed ? parsed.filter : toFilter(model, types));
    if (filter.length > filterMaxLength) return setProblem(`This search is too long (${filter.length} of ${filterMaxLength} characters). Remove some conditions.`);
    setProblem(null);
    onSearch(filter);
  };

  return (
    <form
      aria-label="Advanced search"
      className="grid gap-3 text-sm"
      onSubmit={(e) => {
        e.preventDefault();
        search();
      }}
    >
      {text === null ? (
        <>
          <div className="grid w-64 gap-1.5">
            <Label htmlFor={`${id}-type`}>Work item type</Label>
            <Select id={`${id}-type`} value={model.typeKey} onChange={(e) => change({ ...model, typeKey: e.target.value })}>
              <option value="">Any type (shared fields only)</option>
              {creatableTypes(types).map((t) => (
                <option key={t.key} value={t.key}>
                  {t.name}
                </option>
              ))}
            </Select>
          </div>
          {type.isError && (
            <p role="alert" className="text-destructive">
              {type.error.message}
            </p>
          )}
          <GroupEditor node={model.root} depth={0} position="" fields={fields} loading={model.typeKey !== "" && type.isPending} onReplace={replace} />
        </>
      ) : (
        <div className="grid gap-1.5">
          <label htmlFor={`${id}-json`}>Search as JSON Logic</label>
          <Textarea id={`${id}-json`} aria-describedby={`${id}-hint`} className="min-h-40 font-mono" value={text} onChange={(e) => setText(e.target.value)} />
          <p id={`${id}-hint`} className="text-xs text-muted-foreground">
            Fields are named as in the API, such as status, category or ext.site. Use contains for text in any case, in for lists, and ago or fromNow for relative dates.
          </p>
        </div>
      )}
      {problem && (
        <p role="alert" className="text-destructive">
          {problem}
        </p>
      )}
      <div className="flex flex-wrap gap-2">
        <Button type="submit">Run search</Button>
        {text === null ? (
          <Button
            variant="ghost"
            onClick={() => {
              const waiting = unfinished();
              setProblem(waiting);
              if (waiting === null) setText(JSON.stringify(toFilter(model, types), null, 2));
            }}
          >
            Edit as JSON
          </Button>
        ) : (
          <Button
            variant="ghost"
            disabled={parsed !== null && "error" in parsed}
            onClick={() => {
              if (parsed === null || "error" in parsed) return;
              change(fromFilter(parsed.filter, types));
              setText(null);
            }}
          >
            Use the builder
          </Button>
        )}
      </div>
    </form>
  );
}

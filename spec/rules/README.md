# Rule engine vectors

Language-neutral test cases for the rule engine: the C# `RuleEngine`
(`tests/Noetrum.Modules.Metadata.Tests/RuleVectorTests.cs`) and the TypeScript twin used by forms
(`web/src/forms/ruleEngine.vectors.test.ts`) must both pass every case.

Each case gives the type's `fields` and effective `rules` (shaped like the API's `FieldDto` and
`RuleDto`), a `record` and optional `previous` (omitted means create), and the expected result:

- `record`: the record after rules ran.
- `errors`: `{ path, code, ruleKey }`, compared ignoring order.
- `applied`: `"ruleKey:path"` for each value a rule set, in order.
- `form`: field state for the resulting record (`required`, `readOnly`, `hidden` sorted;
  `allowedOptions` per restricted field).

Field type checks (`invalid_type`, `unknown_field`) are server-only, so cases avoid them.

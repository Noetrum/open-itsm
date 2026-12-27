using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Contracts;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// The live OpenAPI document: <c>/api/v1/types/{key}/items</c> for every concrete work item type, with that
/// type's own extension fields, choices and statuses, built from the current metadata on each request. Unlike
/// the static document it changes whenever an administrator adds a type or field, so client generators can
/// produce typed models for a tenant's configuration.
/// </summary>
public sealed partial class TypeApiDocument(ITypeCatalog catalog, ITypeSchemaService schemas, ILogger<TypeApiDocument> logger)
{
    public const string OpenApiVersion = "3.1.1";

    /// <summary>Properties of <see cref="WorkItemDto"/>, described by hand; a test keeps them in step with the record.</summary>
    internal static IReadOnlyList<string> ItemProperties => [.. ItemCore().Select(p => p.Key), "itil"];

    /// <summary>Properties of <see cref="CreateWorkItemRequest"/> except the type, which the path supplies.</summary>
    /// <remarks>Each type's document lists only its own ITIL fields; this is all of them, as the request record has.</remarks>
    internal static IReadOnlyList<string> CreateProperties => [.. CreateCore().Select(p => p.Key), .. CoreTypeFields.AllPaths];

    public async Task<JsonObject> BuildAsync(CancellationToken cancellationToken)
    {
        var paths = new JsonObject();
        var components = new JsonObject
        {
            ["PersonRef"] = Obj(("id", Uuid()), ("displayName", Str())),
            ["GroupRef"] = Obj(("id", Uuid()), ("key", Str()), ("name", Str())),
            ["Problem"] = new JsonObject
            {
                ["type"] = "object",
                ["description"] = "RFC 9457 problem details. Validation problems add 'errors': field path to messages.",
                ["properties"] = new JsonObject
                {
                    ["title"] = Str(),
                    ["status"] = new JsonObject { ["type"] = "integer" },
                    ["detail"] = Str(),
                    ["errors"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "array", ["items"] = Str() } },
                },
            },
        };

        var types = (await catalog.ListTypesAsync(cancellationToken))
            .Where(t => t.Family == BaseFamily.WorkItem && !t.IsAbstract)
            .OrderBy(t => t.Key, StringComparer.Ordinal)
            .ToList();
        foreach (var type in types)
        {
            var fields = await catalog.GetFieldsAsync(type.Key, cancellationToken) ?? [];
            var lifecycle = await schemas.GetLifecycleAsync(type.Key, cancellationToken);
            var name = SchemaName(type.Key);
            components[$"{name}Ext"] = ExtSchema(type, fields);
            components[name] = ItemSchema(type, name);
            components[$"{name}Create"] = CreateSchema(type, name);
            components[$"{name}Patch"] = PatchSchema(type, name, lifecycle);
            components[$"{name}Page"] = Obj(("items", new JsonObject { ["type"] = "array", ["items"] = Ref(name) }), ("nextBefore", Nullable(Uuid())));
            AddPaths(paths, type, name);
        }

        LogBuilt(logger, types.Count);
        return new JsonObject
        {
            ["openapi"] = OpenApiVersion,
            ["info"] = new JsonObject
            {
                ["title"] = "Noetrum ITSM type API",
                ["version"] = "v1",
                ["description"] = "Generated from this installation's types and fields. It changes when administrators add types or fields; "
                    + "the static document at /openapi/v1.json describes everything else. Unknown enum values may appear as the API grows.",
            },
            ["security"] = new JsonArray(new JsonObject { ["bearer"] = new JsonArray() }),
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject
                {
                    ["bearer"] = new JsonObject
                    {
                        ["type"] = "http",
                        ["scheme"] = "bearer",
                        ["description"] = "An OAuth access token, or an integration API key (nk_...).",
                    },
                },
                ["schemas"] = components,
            },
        };
    }

    private static void AddPaths(JsonObject paths, TypeSchemaInfo type, string name)
    {
        var tag = new JsonArray(type.Name);
        var basePath = $"/api/v1/types/{type.Key}/items";
        paths[basePath] = new JsonObject
        {
            ["get"] = Operation($"List{name}", tag, $"{type.Name} items visible to the caller, newest first.",
                [Query("status", Str()), Query("before", Uuid()), Query("limit", new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = WorkItemService.MaxPageSize }), Query("filter", Str()), Query("q", Str())],
                body: null, ("200", Ref($"{name}Page"))),
            ["post"] = Operation($"Create{name}", tag, $"Create a {type.Name} item.", [], Body($"{name}Create", "application/json"), ("201", Ref(name))),
        };
        paths[$"{basePath}/{{id}}"] = new JsonObject
        {
            ["parameters"] = new JsonArray(PathParam("id", Uuid())),
            ["get"] = Operation($"Get{name}", tag, "The ETag header is the version to send as If-Match.", [], body: null, ("200", Ref(name))),
            ["patch"] = Operation($"Update{name}", tag, "JSON Merge Patch. Requires If-Match.", [Header("If-Match", required: true)], Body($"{name}Patch", "application/merge-patch+json"), ("200", Ref(name))),
        };
        paths[$"{basePath}/external/{{externalId}}"] = new JsonObject
        {
            ["parameters"] = new JsonArray(PathParam("externalId", Str())),
            ["get"] = Operation($"Get{name}ByExternalId", tag, "The item the calling integration linked to this id.", [], body: null, ("200", Ref(name))),
            ["put"] = Operation($"Upsert{name}ByExternalId", tag,
                "Integrations only. Creates the item linked to this id (201), or applies the body as a merge patch to it (200). "
                + "If-None-Match: * only creates; If-Match only updates that version.",
                [Header("If-Match", required: false), Header("If-None-Match", required: false)],
                Body($"{name}Create", "application/json"),
                ("200", Ref(name)),
                ("201", Ref(name))),
        };
    }

    private static JsonObject ExtSchema(TypeSchemaInfo type, IReadOnlyList<FieldSchemaInfo> fields)
    {
        var properties = new JsonObject();
        foreach (var field in fields.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var schema = FieldSchema(field);
            schema["title"] = field.Label;
            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(field.Description))
            {
                notes.Add(field.Description.Trim());
            }

            // Not listed under "required": a default rule may fill the value, and conditions depend on the record.
            if (field.IsRequired)
            {
                notes.Add("Required.");
            }
            else if (field.RequiredWhen)
            {
                notes.Add("Required under a condition.");
            }

            if (!string.Equals(field.DeclaredOn, type.Key, StringComparison.Ordinal))
            {
                notes.Add($"Inherited from {field.DeclaredOn}.");
            }

            if (notes.Count > 0)
            {
                schema["description"] = string.Join(' ', notes);
            }

            properties[field.Key] = schema;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = $"Administrator-defined fields of {type.Name}. Other keys are rejected.",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
    }

    internal static JsonObject FieldSchema(FieldSchemaInfo field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Type switch
        {
            "Text" or "LongText" => field.MaxLength is { } max ? new JsonObject { ["type"] = "string", ["maxLength"] = max } : Str(),
            "WholeNumber" => new JsonObject { ["type"] = "integer" },
            "Number" => new JsonObject { ["type"] = "number" },
            "Boolean" => new JsonObject { ["type"] = "boolean" },
            "Date" => new JsonObject { ["type"] = "string", ["format"] = "date" },
            "DateTime" => new JsonObject { ["type"] = "string", ["format"] = "date-time" },
            "Choice" => Choice(field.Choices),
            "MultiChoice" => new JsonObject { ["type"] = "array", ["items"] = Choice(field.Choices), ["uniqueItems"] = true },
            "Person" or "Group" => Uuid(),
            "Reference" => field.ReferenceTypeKey is { } target ? WithDescription(Uuid(), $"Id of a {target}.") : Uuid(),

            // A field type added later than this document generator: any value, rather than a wrong schema.
            _ => new JsonObject(),
        };
    }

    private static JsonObject ItemSchema(TypeSchemaInfo type, string name)
    {
        var properties = new JsonObject();
        foreach (var (key, schema) in ItemCore())
        {
            properties[key] = schema;
        }

        properties["typeKey"] = new JsonObject { ["type"] = "string", ["const"] = type.Key };
        properties["ext"] = Ref($"{name}Ext");
        properties["itil"] = new JsonObject
        {
            ["type"] = "object",
            ["description"] = "Built-in ITIL fields; only those of this type are ever set. requestedForId appears as requestedFor.",
            ["properties"] = ItilProperties(type, forRead: true),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = $"A {type.Name} work item.",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. ItemCore().Where(p => p.Key is not ("description" or "assignmentGroup" or "assignee" or "resolvedAt" or "closedAt" or "catalogRequest")).Select(p => (JsonNode?)p.Key)]),
        };
    }

    private static JsonObject CreateSchema(TypeSchemaInfo type, string name)
    {
        var properties = new JsonObject();
        foreach (var (key, schema) in CreateCore())
        {
            properties[key] = schema;
        }

        properties["ext"] = Ref($"{name}Ext");
        foreach (var (key, schema) in ItilProperties(type, forRead: false))
        {
            properties[key] = schema!.DeepClone();
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["description"] = $"A new {type.Name}. The type comes from the path.",
            ["properties"] = properties,
            ["required"] = new JsonArray("title"),
        };
    }

    private static JsonObject PatchSchema(TypeSchemaInfo type, string name, LifecycleInfo? lifecycle)
    {
        var status = Str();
        if (lifecycle is not null)
        {
            status["enum"] = new JsonArray([.. lifecycle.Statuses.Where(s => s.IsActive).Select(s => (JsonNode?)s.Key)]);
            status["description"] = "Moves along the lifecycle: only transitions it allows succeed.";
        }

        var patch = new JsonObject
        {
            ["type"] = "object",
            ["description"] = $"Changes to a {type.Name}, as JSON Merge Patch: send only what changes; null clears.",
            ["properties"] = new JsonObject
            {
                ["title"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = Domain.WorkItem.TitleMaxLength },
                ["description"] = Nullable(new JsonObject { ["type"] = "string", ["maxLength"] = Domain.WorkItem.DescriptionMaxLength }),
                ["priority"] = Priority(),
                ["status"] = status,
                ["assignmentGroupId"] = Nullable(Uuid()),
                ["assigneeId"] = Nullable(Uuid()),
                ["ext"] = Ref($"{name}Ext"),
            },
            ["additionalProperties"] = false,
        };
        foreach (var (key, schema) in ItilProperties(type, forRead: false))
        {
            patch["properties"]![key] = schema!.DeepClone();
        }

        return patch;
    }

    /// <summary>The type's built-in ITIL fields. Choice values are keys of admin-editable lists, so they aren't enumerated here.</summary>
    private static JsonObject ItilProperties(TypeSchemaInfo type, bool forRead)
    {
        var properties = new JsonObject();
        foreach (var field in CoreTypeFields.For(type.CoreTypeKey))
        {
            var schema = field.Kind switch
            {
                CoreFieldKind.Choice => WithDescription(Str(), $"{field.Label}: a value key from the '{field.ListKey}' list (GET /api/v1/lists/{field.ListKey})."
                    + (field.ParentPath is { } parent ? $" It must belong under the chosen {parent}." : string.Empty)),
                CoreFieldKind.Level => new JsonObject
                {
                    ["type"] = "integer",
                    ["enum"] = new JsonArray([.. field.Levels!.Select(l => (JsonNode?)l.Value)]),
                    ["description"] = $"{field.Label}: " + string.Join(", ", field.Levels!.Select(l => $"{l.Value} {l.Label}")) + ".",
                },
                CoreFieldKind.Boolean => new JsonObject { ["type"] = "boolean" },
                CoreFieldKind.LongText => new JsonObject { ["type"] = "string", ["maxLength"] = field.MaxLength },
                CoreFieldKind.Person when forRead => Ref("PersonRef"),
                CoreFieldKind.Person => WithDescription(Uuid(), $"{field.Label}: a person id. They can see the item like its requester."),
                CoreFieldKind.DateTime when field.NotBeforePath is { } earliest => WithDescription(DateTime(), $"{field.Label}: never before {earliest}."),
                CoreFieldKind.DateTime => DateTime(),
                _ => new JsonObject(),
            };
            if (field.RequiredToResolve)
            {
                schema["description"] = ((string?)schema["description"] ?? field.Label) + " Required to resolve or close.";
            }

            properties[forRead && field.Kind == CoreFieldKind.Person ? field.Path[..^2] : field.Path] = Nullable(schema);
        }

        return properties;
    }

    private static List<KeyValuePair<string, JsonObject>> ItemCore() =>
    [
        new("id", Uuid()),
        new("number", WithDescription(Str(), "Human-friendly number, e.g. INC000123.")),
        new("typeKey", Str()),
        new("coreTypeKey", Str()),
        new("title", Str()),
        new("description", Nullable(Str())),
        new("status", Str()),
        new("statusLabel", Str()),
        new("stateCategory", WithDescription(Str(), "New, Active, Pending, Resolved or Closed. Extensible: treat unknown values as Active.")),
        new("priority", Priority()),
        new("requester", Ref("PersonRef")),
        new("createdBy", Ref("PersonRef")),
        new("assignmentGroup", Nullable(Ref("GroupRef"))),
        new("assignee", Nullable(Ref("PersonRef"))),
        new("createdAt", DateTime()),
        new("updatedAt", DateTime()),
        new("resolvedAt", Nullable(DateTime())),
        new("closedAt", Nullable(DateTime())),
        new("ext", new JsonObject()),
        new("catalogRequest", WithDescription(Nullable(CatalogRequest()), "What was requested from the service catalog. Only given when reading a single item.")),
    ];

    private static JsonObject CatalogRequest() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["itemKey"] = Str(),
            ["itemName"] = Str(),
            ["answers"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["key"] = Str(),
                        ["label"] = Str(),
                        ["type"] = WithDescription(Str(), "Extensible: treat unknown types as text."),
                        ["value"] = new JsonObject(),
                        ["text"] = WithDescription(Str(), "The answer to show."),
                    },
                },
            },
        },
    };

    private static List<KeyValuePair<string, JsonObject>> CreateCore() =>
    [
        new("title", new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = Domain.WorkItem.TitleMaxLength }),
        new("description", Nullable(new JsonObject { ["type"] = "string", ["maxLength"] = Domain.WorkItem.DescriptionMaxLength })),
        new("priority", Priority()),
        new("requesterId", WithDescription(Nullable(Uuid()), "Defaults to the caller. Anyone else needs workitems.create_on_behalf.")),
        new("assignmentGroupId", Nullable(Uuid())),
        new("assigneeId", WithDescription(Nullable(Uuid()), "Needs an assignment group the person belongs to.")),
        new("ext", new JsonObject()),
    ];

    /// <summary><c>security_incident</c> becomes <c>SecurityIncident</c>, a name generators turn into a class.</summary>
    public static string SchemaName(string typeKey)
    {
        ArgumentNullException.ThrowIfNull(typeKey);
        var builder = new StringBuilder(typeKey.Length);
        foreach (var part in typeKey.Split(['_', '-', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            builder.Append(char.ToUpperInvariant(part[0])).Append(part.AsSpan(1));
        }

        var name = builder.ToString();
        return name.Length > 0 && char.IsLetter(name[0]) ? name : "T" + name;
    }

    private static JsonObject Operation(string operationId, JsonArray tag, string summary, JsonNode[] parameters, JsonObject? body, params (string Status, JsonObject Schema)[] responses)
    {
        var responseObject = new JsonObject();
        foreach (var (status, schema) in responses)
        {
            responseObject[status] = new JsonObject
            {
                ["description"] = status == "201" ? "Created" : "OK",
                ["headers"] = new JsonObject { ["ETag"] = new JsonObject { ["schema"] = Str() } },
                ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = schema } },
            };
        }

        foreach (var (status, description) in new[] { ("400", "Invalid request"), ("401", "Not signed in"), ("403", "Not allowed"), ("404", "Not found") })
        {
            responseObject[status] = new JsonObject
            {
                ["description"] = description,
                ["content"] = new JsonObject { ["application/problem+json"] = new JsonObject { ["schema"] = Ref("Problem") } },
            };
        }

        var operation = new JsonObject
        {
            ["operationId"] = operationId,
            ["tags"] = tag.DeepClone(),
            ["summary"] = summary,
            ["responses"] = responseObject,
        };
        if (parameters.Length > 0)
        {
            operation["parameters"] = new JsonArray(parameters);
        }

        if (body is not null)
        {
            operation["requestBody"] = body;
        }

        return operation;
    }

    private static JsonObject Body(string schema, string contentType) => new()
    {
        ["required"] = true,
        ["content"] = new JsonObject { [contentType] = new JsonObject { ["schema"] = Ref(schema) } },
    };

    private static JsonObject Query(string name, JsonObject schema) => new() { ["name"] = name, ["in"] = "query", ["schema"] = schema };

    private static JsonObject PathParam(string name, JsonObject schema) => new() { ["name"] = name, ["in"] = "path", ["required"] = true, ["schema"] = schema };

    private static JsonObject Header(string name, bool required) => new() { ["name"] = name, ["in"] = "header", ["required"] = required, ["schema"] = Str() };

    private static JsonObject Obj(params (string Key, JsonObject Schema)[] properties)
    {
        var props = new JsonObject();
        foreach (var (key, schema) in properties)
        {
            props[key] = schema;
        }

        return new JsonObject { ["type"] = "object", ["properties"] = props };
    }

    private static JsonObject Ref(string name) => new() { ["$ref"] = $"#/components/schemas/{name}" };

    private static JsonObject Str() => new() { ["type"] = "string" };

    private static JsonObject Uuid() => new() { ["type"] = "string", ["format"] = "uuid" };

    private static JsonObject DateTime() => new() { ["type"] = "string", ["format"] = "date-time" };

    private static JsonObject Priority() => new() { ["type"] = "integer", ["minimum"] = Domain.WorkItem.MinPriority, ["maximum"] = Domain.WorkItem.MaxPriority };

    private static JsonObject Choice(IReadOnlyList<string> choices) =>
        choices.Count > 0 ? new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(c => (JsonNode?)c)]) } : Str();

    private static JsonObject Nullable(JsonObject schema) => new() { ["oneOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }) };

    private static JsonObject WithDescription(JsonObject schema, string description)
    {
        schema["description"] = description;
        return schema;
    }

    [LoggerMessage(EventId = 4030, Level = LogLevel.Debug, Message = "Built the live type API document for {TypeCount} work item types")]
    private static partial void LogBuilt(ILogger logger, int typeCount);
}

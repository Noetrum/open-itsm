using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// A command's patch, read. Unlike a work item's, its core values mean the same on every item, so they are checked when
/// the command is saved. Extension fields depend on the item's type and rules and are checked when it runs.
/// </summary>
internal sealed record CiCommandPatch(CiStatus? Status, bool SetsOwnerGroup, Guid? OwnerGroupId, JsonObject? Ext, string? Name = null, bool SetsDescription = false, string? Description = null)
{
    private const string Fields = "status, ownerGroupId and ext";

    /// <param name="withText">Whether it may set the name and description, which saved commands leave to people.</param>
    public static (CiCommandPatch? Patch, string? Error) Read(JsonObject patch, bool withText = false)
    {
        CiStatus? status = null;
        Guid? ownerGroupId = null;
        JsonObject? ext = null;
        string? name = null;
        string? description = null;
        foreach (var (field, value) in patch)
        {
            switch (field)
            {
                case "name" when withText:
                    if (Text(value) is not { } newName || string.IsNullOrWhiteSpace(newName))
                    {
                        return (null, "'name' must be text, and can't be cleared.");
                    }

                    name = newName;
                    break;
                case "description" when withText:
                    if (value is not null && Text(value) is null)
                    {
                        return (null, "'description' must be text, or null for none.");
                    }

                    description = Text(value);
                    break;
                case "status" when Text(value) is { } text && Enum.GetNames<CiStatus>().Contains(text, StringComparer.Ordinal):
                    status = Enum.Parse<CiStatus>(text);
                    break;
                case "status":
                    return (null, $"'status' must be one of {string.Join(", ", Enum.GetNames<CiStatus>())}.");
                case "ownerGroupId" when value is null:
                    break;
                case "ownerGroupId" when Guid.TryParse(Text(value), out var id):
                    ownerGroupId = id;
                    break;
                case "ownerGroupId":
                    return (null, "'ownerGroupId' must be a group's id, or null for none.");
                case "ext" when value is JsonObject { Count: > 0 } fields:
                    ext = fields;
                    break;
                case "ext":
                    return (null, "'ext' must be an object of extension fields.");
                default:
                    return (null, $"'{field}' can't be set this way. Only {(withText ? "name, description, " : "")}{Fields} can.");
            }
        }

        return (new CiCommandPatch(status, patch.ContainsKey("ownerGroupId"), ownerGroupId, ext, name, patch.ContainsKey("description"), description), null);
    }

    /// <summary>The whole item with the patch merged in; fields it doesn't name stay as they are.</summary>
    public UpdateConfigurationItemRequest ApplyTo(ConfigurationItem item)
    {
        var ext = item.Ext.DeepClone().AsObject();
        foreach (var (key, value) in Ext ?? [])
        {
            if (value is null)
            {
                ext.Remove(key);
            }
            else
            {
                ext[key] = value.DeepClone();
            }
        }

        return new UpdateConfigurationItemRequest(
            Name ?? item.Name, SetsDescription ? Description : item.Description, Status ?? item.Status, SetsOwnerGroup ? OwnerGroupId : item.OwnerGroupId, ext);
    }

    private static string? Text(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
}

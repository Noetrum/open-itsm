namespace Noetrum.Modules.Cmdb.Data;

/// <summary>What the SourcePrecedence migration makes of items that existed before it. Kept apart from the generated code so it can be tested.</summary>
internal static class SourcePrecedenceBackfill
{
    /// <summary>The one integration an item could have becomes its first link. Each item has at most one, so its id serves as the link's.</summary>
    public const string Links = """
        INSERT INTO cmdb.item_sources (id, item_id, source, external_id, linked_at, last_seen_at, missing_since, missing_status)
        SELECT id, id, external_source, external_id, created_at, last_seen_at, missing_since,
            CASE WHEN missing_since IS NOT NULL AND status_before_missing IS NOT NULL THEN status END
        FROM cmdb.configuration_items
        WHERE external_source IS NOT NULL AND external_id IS NOT NULL
        ON CONFLICT DO NOTHING;
        """;

    /// <summary>
    /// Nobody recorded who set which field, so every value is taken to be the integration's, or people's when none syncs
    /// the item.
    /// </summary>
    public const string FieldSources = """
        UPDATE cmdb.configuration_items i
        SET field_sources = jsonb_strip_nulls(jsonb_build_object(
                'name', o.owner,
                'status', o.owner,
                'description', CASE WHEN i.description IS NOT NULL THEN o.owner END,
                'ownerGroupId', CASE WHEN i.owner_group_id IS NOT NULL THEN o.owner END))
            || COALESCE((SELECT jsonb_object_agg('ext.' || e.key, o.owner) FROM jsonb_each(i.ext) e
                WHERE e.value NOT IN ('null'::jsonb, '""'::jsonb, '[]'::jsonb)), '{}'::jsonb)
        FROM (SELECT id, COALESCE('client:' || external_source, 'people') AS owner FROM cmdb.configuration_items) o
        WHERE o.id = i.id AND i.field_sources = '{}'::jsonb;
        """;
}

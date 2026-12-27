using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Noetrum.Persistence;

/// <summary>Postgres <c>jsonb</c> functions for LINQ queries. They only run in the database.</summary>
public static class JsonbFunctions
{
    private static readonly StringTypeMapping Text = new("text", System.Data.DbType.String);
    private static readonly StringTypeMapping Jsonb = new("jsonb", System.Data.DbType.String);
    private static readonly StringTypeMapping JsonPath = new("jsonpath", System.Data.DbType.String);
    private static readonly BoolTypeMapping Bool = new("boolean", System.Data.DbType.Boolean);
    private static readonly DateTimeOffsetTypeMapping Time = new("timestamp with time zone", System.Data.DbType.DateTimeOffset);

    /// <summary>
    /// <c>jsonb_path_exists</c>. Within the path's filters, a comparison between different types is false rather than an error.
    /// </summary>
    /// <param name="path">A SQL/JSON path. Pass values in <paramref name="variables"/> rather than writing them into the path.</param>
    /// <param name="variables">A JSON object with the path's variables.</param>
    public static bool PathExists(JsonObject document, string path, string variables) => throw DatabaseOnly();

    /// <summary>The value under a top-level key as a time, or null when it's missing or isn't one.</summary>
    public static DateTimeOffset? TimeOrNull(JsonObject document, string key) => throw DatabaseOnly();

    /// <summary>Makes the functions available to the context's queries. They're built into Postgres, so this needs no migration.</summary>
    public static ModelBuilder HasJsonbFunctions(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var pathExists = modelBuilder.HasDbFunction(() => PathExists(default!, default!, default!)).HasTranslation(TranslatePathExists);
        pathExists.HasParameter("document").HasStoreType("jsonb");
        pathExists.HasParameter("path").HasStoreType("text");
        pathExists.HasParameter("variables").HasStoreType("text");

        var time = modelBuilder.HasDbFunction(() => TimeOrNull(default!, default!)).HasTranslation(TranslateTime);
        time.HasParameter("document").HasStoreType("jsonb");
        time.HasParameter("key").HasStoreType("text");
        return modelBuilder;
    }

    /// <summary><c>jsonb_path_exists(document, path::jsonpath, variables::jsonb)</c>; parameters arrive as text.</summary>
    private static SqlFunctionExpression TranslatePathExists(IReadOnlyList<SqlExpression> arguments) => new(
        "jsonb_path_exists",
        [arguments[0], Cast(arguments[1], JsonPath), Cast(arguments[2], Jsonb)],
        nullable: true,
        argumentsPropagateNullability: [true, true, true],
        typeof(bool),
        Bool);

    private static SqlUnaryExpression Cast(SqlExpression text, StringTypeMapping type) => new(ExpressionType.Convert, text, typeof(string), type);

    /// <summary><c>CASE WHEN pg_input_is_valid(value, 'timestamptz') THEN value::timestamptz END</c>, so other text can't fail the query.</summary>
    private static CaseExpression TranslateTime(IReadOnlyList<SqlExpression> arguments)
    {
        var value = new SqlFunctionExpression("jsonb_extract_path_text", arguments, nullable: true, argumentsPropagateNullability: [true, true], typeof(string), Text);
        var isTime = new SqlFunctionExpression(
            "pg_input_is_valid", [value, new SqlConstantExpression("timestamptz", Text)], nullable: true, argumentsPropagateNullability: [true, true], typeof(bool), Bool);
        return new CaseExpression([new CaseWhenClause(isTime, new SqlUnaryExpression(ExpressionType.Convert, value, typeof(DateTimeOffset), Time))]);
    }

    private static InvalidOperationException DatabaseOnly() => new("This function only runs in the database.");
}

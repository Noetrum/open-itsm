namespace Noetrum.Migrations.SqlServer;

/// <summary>
/// The SQL Server functions behind <c>JsonbFunctions</c>. Each is one statement, so the server can inline it into the
/// query. To change one, add a migration that runs <c>CREATE OR ALTER</c>; don't edit what a released migration ran.
/// </summary>
internal static class JsonFunctionSql
{
    /// <summary>
    /// Whether a document passes a test: <c>{"key", "op", "v"}</c> as written by <c>JsonDocumentAccess</c>. As in Postgres
    /// paths, a list passes when any of its items does, and values of different types never match. <c>is</c> compares a
    /// single value only (never a list), and <c>range</c> looks for text between two others under any of several keys.
    /// </summary>
    public const string CreateMatches = """
        CREATE FUNCTION outbox.json_matches(@document nvarchar(max), @test nvarchar(max)) RETURNS bit
        AS
        BEGIN
            RETURN CASE WHEN EXISTS (
                SELECT 1
                FROM (SELECT JSON_VALUE(@test, '$.op') COLLATE Latin1_General_100_BIN2 AS op, JSON_VALUE(@test, '$.key') COLLATE Latin1_General_100_BIN2 AS [key]) AS t
                CROSS JOIN OPENJSON(@document) AS field
                CROSS APPLY (
                    SELECT field.[value] COLLATE Latin1_General_100_BIN2 AS [value], field.[type] WHERE field.[type] <> 4
                    UNION ALL
                    SELECT item.[value] COLLATE Latin1_General_100_BIN2, item.[type]
                    FROM OPENJSON(CASE WHEN field.[type] = 4 THEN field.[value] ELSE N'[]' END) AS item
                ) AS found
                OUTER APPLY (
                    SELECT v.[value] COLLATE Latin1_General_100_BIN2 AS [value], v.[type] FROM OPENJSON(@test) AS v WHERE v.[key] = N'v' AND v.[type] <> 4
                    UNION ALL
                    SELECT item.[value] COLLATE Latin1_General_100_BIN2, item.[type]
                    FROM OPENJSON(@test) AS v
                    CROSS APPLY OPENJSON(CASE WHEN v.[type] = 4 THEN v.[value] ELSE N'[]' END) AS item
                    WHERE v.[key] = N'v'
                ) AS wanted
                WHERE (field.[key] COLLATE Latin1_General_100_BIN2 = t.[key] AND (
                        (t.op = 'has' AND found.[type] <> 0)
                        OR (t.op IN ('text', 'itext') AND field.[type] = 1 AND (
                            CHARINDEX(wanted.[value], found.[value]) > 0
                            OR (t.op = 'itext' AND CHARINDEX(LOWER(wanted.[value]), LOWER(found.[value])) > 0)))
                        OR (found.[type] = wanted.[type] AND (
                            ((t.op IN ('==', 'any') OR (t.op = 'item' AND field.[type] = 4) OR (t.op = 'is' AND field.[type] <> 4)) AND (
                                (found.[type] IN (1, 3) AND found.[value] = wanted.[value] AND DATALENGTH(found.[value]) = DATALENGTH(wanted.[value]))
                                OR (found.[type] = 2 AND TRY_CAST(found.[value] AS float) = TRY_CAST(wanted.[value] AS float))))
                            OR (found.[type] = 1 AND (
                                (t.op = '>' AND found.[value] > wanted.[value]) OR (t.op = '>=' AND found.[value] >= wanted.[value])
                                OR (t.op = '<' AND found.[value] < wanted.[value]) OR (t.op = '<=' AND found.[value] <= wanted.[value])))
                            OR (found.[type] = 2 AND (
                                (t.op = '>' AND TRY_CAST(found.[value] AS float) > TRY_CAST(wanted.[value] AS float))
                                OR (t.op = '>=' AND TRY_CAST(found.[value] AS float) >= TRY_CAST(wanted.[value] AS float))
                                OR (t.op = '<' AND TRY_CAST(found.[value] AS float) < TRY_CAST(wanted.[value] AS float))
                                OR (t.op = '<=' AND TRY_CAST(found.[value] AS float) <= TRY_CAST(wanted.[value] AS float))))))))
                    OR (t.op = 'range' AND found.[type] = 1
                        AND found.[value] >= JSON_VALUE(@test, '$.from') COLLATE Latin1_General_100_BIN2
                        AND found.[value] <= JSON_VALUE(@test, '$.to') COLLATE Latin1_General_100_BIN2
                        AND field.[key] COLLATE Latin1_General_100_BIN2 IN (SELECT k.[value] COLLATE Latin1_General_100_BIN2 FROM OPENJSON(@test, '$.keys') AS k))
            ) THEN 1 ELSE 0 END;
        END
        """;

    /// <summary>The value under a key as a time, or null when it's missing or isn't one. Times without an offset are UTC. SQL Server itself wants seconds.</summary>
    public const string CreateTime = """
        CREATE FUNCTION outbox.json_time(@document nvarchar(max), @key nvarchar(100)) RETURNS datetimeoffset
        AS
        BEGIN
            RETURN (SELECT TRY_CAST(CASE WHEN [value] LIKE '____-__-__T__:__[Z+-]%' THEN STUFF([value], 17, 0, ':00') ELSE [value] END AS datetimeoffset) FROM OPENJSON(@document) WHERE [key] COLLATE Latin1_General_100_BIN2 = @key AND [type] = 1);
        END
        """;

    public const string Drop = "DROP FUNCTION outbox.json_matches; DROP FUNCTION outbox.json_time;";
}

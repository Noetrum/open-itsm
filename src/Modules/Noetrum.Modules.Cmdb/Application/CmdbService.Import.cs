using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

public sealed partial class CmdbService
{
    public const int MaxImportRows = 500;

    /// <summary>
    /// Creates many items at once, such as from a spreadsheet. Every row is validated like a single create; if any row
    /// is invalid, nothing is saved and every problem is reported by row (<c>rows[3].name</c>). Rows naming an item
    /// that already exists (same type, same name ignoring case) are left alone, so an import can be re-run. All new
    /// items are saved together.
    /// </summary>
    public async Task<CmdbResult<CiImportResult>> ImportAsync(ImportConfigurationItemsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Rows is not { Count: > 0 } rows || rows.Count > MaxImportRows)
        {
            return CmdbError.Invalid("rows", $"Send between 1 and {MaxImportRows} rows. Split larger imports.");
        }

        var existing = await ExistingAsync(rows, cancellationToken);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var seen = new Dictionary<(string TypeKey, string Name), int>();
        var results = new List<CiImportRowResult>(rows.Count);
        var created = new List<ConfigurationItem>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not { } row)
            {
                Add(errors, $"rows[{i}]", "A row is required.");
                continue;
            }

            var key = (row.TypeKey ?? string.Empty, (row.Name ?? string.Empty).Trim().ToUpperInvariant());
            if (key.Item2.Length > 0 && seen.TryGetValue(key, out var first))
            {
                Add(errors, $"rows[{i}].name", $"Row {first + 1} already has this type and name.");
                continue;
            }

            seen[key] = i;
            if (existing.TryGetValue(key, out var existingId))
            {
                results.Add(new CiImportRowResult(i, CiImportOutcome.Existing, existingId));
                continue;
            }

            var built = await BuildAsync(row, external: null, cancellationToken);
            if (built.Value is { } item)
            {
                created.Add(item);
                results.Add(new CiImportRowResult(i, request.DryRun ? CiImportOutcome.WouldCreate : CiImportOutcome.Created, request.DryRun ? null : item.Id));
                continue;
            }

            foreach (var (path, messages) in built.Error!.Errors)
            {
                foreach (var message in messages)
                {
                    Add(errors, path.Length == 0 ? $"rows[{i}]" : $"rows[{i}].{path}", message);
                }
            }
        }

        if (errors.Count > 0)
        {
            LogImportRefused(logger, rows.Count, errors.Count);
            return CmdbError.Invalid(errors);
        }

        if (!request.DryRun && created.Count > 0)
        {
            foreach (var item in created)
            {
                Add(item);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        var existingCount = results.Count(r => r.Outcome == CiImportOutcome.Existing);
        LogImported(logger, request.DryRun, created.Count, existingCount);
        return new CiImportResult(request.DryRun, created.Count, existingCount, results);
    }

    /// <summary>Items that already exist for the rows, by type and upper-cased name.</summary>
    private async Task<Dictionary<(string TypeKey, string Name), Guid>> ExistingAsync(IReadOnlyList<CreateConfigurationItemRequest?> rows, CancellationToken cancellationToken)
    {
        var typeKeys = rows.Select(r => r?.TypeKey).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var names = rows.Select(r => r?.Name?.Trim().ToUpperInvariant()).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        // EF translates ToUpper() to SQL upper(), which runs in the database, so no .NET culture is involved
        // (ToUpperInvariant has no translation). The names it's compared with are upper-cased invariantly above.
#pragma warning disable CA1304, CA1311
        var matches = await db.Items.AsNoTracking()
            .Where(i => typeKeys.Contains(i.TypeKey) && names.Contains(i.Name.ToUpper()))
#pragma warning restore CA1304, CA1311
            .OrderBy(i => i.Id)
            .Select(i => new { i.Id, i.TypeKey, i.Name })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<(string TypeKey, string Name), Guid>();
        foreach (var match in matches)
        {
            result.TryAdd((match.TypeKey, match.Name.ToUpperInvariant()), match.Id);
        }

        return result;
    }

    [LoggerMessage(EventId = 12006, Level = LogLevel.Information, Message = "Imported configuration items (dry run {DryRun}): {Created} new, {Existing} already existed")]
    private static partial void LogImported(ILogger logger, bool dryRun, int created, int existing);

    [LoggerMessage(EventId = 12007, Level = LogLevel.Information, Message = "Refused an import of {RowCount} configuration items with {ErrorCount} invalid fields")]
    private static partial void LogImportRefused(ILogger logger, int rowCount, int errorCount);
}

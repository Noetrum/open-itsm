using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.Cmdb.Data;

/// <summary>A few one-click edits for the sample organisation's configuration items.</summary>
internal sealed class CmdbSampleCommands(CmdbDbContext db, CiCommandService commands) : ISampleDataLoader
{
    private static CreateCiCommandRequest[] Commands(SampleDataSet data) =>
    [
        new("into_service", "configuration_item", "Put into service", new() { ["status"] = "Active" }, Order: 10),
        new("into_storage", "hardware", "Put into storage", new() { ["status"] = "Inactive" }, Order: 20),
        new("to_server_team", "server", "Hand to the server team", new() { ["ownerGroupId"] = data.Get(SampleDataSet.Kinds.Group, "server-team").ToString() }, Order: 30),
        new("retire", "configuration_item", "Retire", new() { ["status"] = "Retired" }, Order: 90),
    ];

    public int Order => 45;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var existing = await db.Commands.Select(c => c.Key).ToListAsync(cancellationToken);
        foreach (var command in Commands(data).Where(c => !existing.Contains(c.Key)))
        {
            SampleDataSet.Check(command.Key, (await commands.CreateAsync(command, cancellationToken)).Error?.Errors);
        }
    }
}

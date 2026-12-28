using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Modules.Settings.Data;

namespace Noetrum.Modules.Settings.Application;

internal sealed class SystemSettingsReader(SettingsDbContext db, SystemSettingCatalog catalog) : ISystemSettings
{
    public async Task<int> GetAsync(string key, CancellationToken cancellationToken)
    {
        var definition = catalog.Find(key) ?? throw new ArgumentException($"No setting '{key}' is registered.", nameof(key));
        var saved = await db.Settings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => (int?)s.Value)
            .SingleOrDefaultAsync(cancellationToken);
        return SystemSettingCatalog.Effective(definition, saved);
    }
}

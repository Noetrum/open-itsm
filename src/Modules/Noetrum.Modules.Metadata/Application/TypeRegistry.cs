using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>
/// Cached <see cref="TypeHierarchy"/>. Writes in this process invalidate immediately; the short
/// time-to-live bounds staleness when several instances run.
/// </summary>
public sealed partial class TypeRegistry(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<TypeRegistry> logger) : IDisposable
{
    public static readonly TimeSpan TimeToLive = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly AsyncLocal<TypeHierarchy?> _preview = new();
    private TypeHierarchy? _hierarchy;
    private DateTimeOffset _loadedAt;

    public async Task<TypeHierarchy> GetAsync(CancellationToken cancellationToken)
    {
        if (_preview.Value is { } preview)
        {
            return preview;
        }

        var cached = _hierarchy;
        if (cached is not null && timeProvider.GetUtcNow() - _loadedAt < TimeToLive)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_hierarchy is not null && timeProvider.GetUtcNow() - _loadedAt < TimeToLive)
            {
                return _hierarchy;
            }

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();

            var types = await db.Types.AsNoTracking().ToListAsync(cancellationToken);
            var fields = await db.Fields.AsNoTracking().ToListAsync(cancellationToken);
            var rules = await db.Rules.AsNoTracking().ToListAsync(cancellationToken);
            var lists = await db.ValueLists.AsNoTracking().Include(l => l.Items).ToListAsync(cancellationToken);
            var lifecycles = await db.Lifecycles.AsNoTracking().ToListAsync(cancellationToken);

            _hierarchy = new TypeHierarchy(types, fields, rules, lists, lifecycles);
            _loadedAt = timeProvider.GetUtcNow();
            LogLoaded(logger, types.Count, fields.Count, rules.Count, lists.Count, lifecycles.Count);
            foreach (var problem in _hierarchy.Problems)
            {
                LogProblem(logger, problem);
            }
            return _hierarchy;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate() => _hierarchy = null;

    /// <summary>
    /// Until disposed, everything the calling async flow does (and nothing else) sees <paramref name="hierarchy"/>
    /// instead of the stored metadata. For checking other modules' configuration against metadata not saved yet.
    /// </summary>
    public IDisposable Preview(TypeHierarchy hierarchy)
    {
        ArgumentNullException.ThrowIfNull(hierarchy);
        _preview.Value = hierarchy;
        return new PreviewScope(this);
    }

    private sealed class PreviewScope(TypeRegistry registry) : IDisposable
    {
        public void Dispose() => registry._preview.Value = null;
    }

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(EventId = 3100, Level = LogLevel.Debug, Message = "Loaded metadata: {Types} admin types, {Fields} fields, {Rules} rules, {Lists} value lists, {Lifecycles} lifecycles")]
    private static partial void LogLoaded(ILogger logger, int types, int fields, int rules, int lists, int lifecycles);

    [LoggerMessage(EventId = 3101, Level = LogLevel.Warning, Message = "Metadata inconsistency: {Problem}")]
    private static partial void LogProblem(ILogger logger, string problem);
}

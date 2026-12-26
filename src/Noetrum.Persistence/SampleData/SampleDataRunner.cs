using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Noetrum.Persistence.SampleData;

/// <summary>Loads the sample organisation once, when it's enabled and the database holds no data of its own yet.</summary>
internal sealed partial class SampleDataRunner(
    IServiceScopeFactory scopeFactory,
    IOptions<SampleDataOptions> options,
    TimeProvider timeProvider,
    ILogger<SampleDataRunner> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Load)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var loaders = scope.ServiceProvider.GetServices<ISampleDataLoader>().OrderBy(l => l.Order).ToList();
        foreach (var loader in loaders)
        {
            if (await loader.HasDataAsync(cancellationToken))
            {
                LogSkipped(logger, loader.GetType().Name);
                return;
            }
        }

        LogLoading(logger, settings.Issuer!);
        var set = new SampleDataSet(settings.Issuer!, timeProvider.GetUtcNow());
        foreach (var loader in loaders)
        {
            LogLoader(logger, loader.GetType().Name);
            await loader.LoadAsync(set, cancellationToken);
        }

        LogLoaded(logger);
    }

    [LoggerMessage(EventId = 2010, Level = LogLevel.Information, Message = "Sample data not loaded: {Loader} found existing data")]
    private static partial void LogSkipped(ILogger logger, string loader);

    [LoggerMessage(EventId = 2011, Level = LogLevel.Warning, Message = "Loading sample data (people of issuer {Issuer}). Don't enable SampleData:Load on a real installation")]
    private static partial void LogLoading(ILogger logger, string issuer);

    [LoggerMessage(EventId = 2012, Level = LogLevel.Debug, Message = "Running sample data loader {Loader}")]
    private static partial void LogLoader(ILogger logger, string loader);

    [LoggerMessage(EventId = 2013, Level = LogLevel.Information, Message = "Sample data loaded")]
    private static partial void LogLoaded(ILogger logger);
}

using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Chat;

/// <summary>How far a channel has read the event feed.</summary>
/// <param name="Cursor">Everything up to here is done.</param>
/// <param name="Since">When the channel was added; it isn't told about anything older.</param>
/// <param name="Done">Events after the cursor that are done too, so a retry doesn't post them twice.</param>
internal sealed record ChannelState(long Cursor, DateTimeOffset Since, IReadOnlyList<string> Done);

/// <summary>Keeps the channels' progress in one file, so a restart neither repeats nor skips messages.</summary>
internal sealed class ChannelStateStore(IOptions<ChatOptions> options) : IDisposable
{
    private readonly string _path = Path.GetFullPath(options.Value.StatePath);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Dictionary<string, ChannelState>? _channels;

    public void Dispose() => _lock.Dispose();

    public async Task<ChannelState?> FindAsync(string channel, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return (await LoadAsync(cancellationToken)).GetValueOrDefault(channel);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAsync(string channel, ChannelState state, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var channels = await LoadAsync(cancellationToken);
            channels[channel] = state;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Written beside the file and moved over it, so a crash halfway leaves the old one whole.
            var temporary = $"{_path}.tmp";
            await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(channels), cancellationToken);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<Dictionary<string, ChannelState>> LoadAsync(CancellationToken cancellationToken)
    {
        if (_channels is null)
        {
            var saved = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, ChannelState>>(await File.ReadAllBytesAsync(_path, cancellationToken)) : null;
            _channels = new Dictionary<string, ChannelState>(saved ?? [], StringComparer.OrdinalIgnoreCase);
        }

        return _channels;
    }
}

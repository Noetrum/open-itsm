using System.Text.RegularExpressions;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Devices;

/// <summary>A program on a device. Null is unknown.</summary>
internal sealed record SoftwareEntry(string Name, string? Version, string? Publisher);

/// <summary>How devices are asked what's installed for everyone who uses them, and how their answers are read.</summary>
internal static partial class SoftwareFacts
{
    /// <summary>The most Noetrum takes for one device.</summary>
    public const int MaxEntries = 10_000;

    /// <summary>
    /// Asks the package manager for <c>name, version, publisher</c> between tabs, one package per line, after a line that says which one
    /// answered. Only reads, works for any user, and is for a POSIX shell. Packages removed but still configured are left out.
    /// </summary>
    public const string LinuxScript = """
        LC_ALL=C; PATH=/usr/sbin:/usr/bin:/sbin:/bin; export LC_ALL PATH
        if command -v dpkg-query >/dev/null 2>&1 && [ -s /var/lib/dpkg/status ]; then echo "packages=dpkg"
          dpkg-query -W -f "\${db:Status-Status}\t\${Package}\t\${Version}\t\${Maintainer}\n" | sed -n "s/^installed\t//p"
        elif command -v rpm >/dev/null 2>&1; then echo "packages=rpm"
          rpm -qa --qf "%{NAME}\t%|EPOCH?{%{EPOCH}:}:{}|%{VERSION}-%{RELEASE}\t%{VENDOR}\n"
        elif [ -r /lib/apk/db/installed ]; then echo "packages=apk"
          sed -n "s/^P:/name=/p; s/^V:/version=/p" /lib/apk/db/installed
        elif command -v pacman >/dev/null 2>&1; then echo "packages=pacman"
          pacman -Q | sed "s/ /\t/"
        fi
        """;

    /// <summary>Only the applications every user of the Mac has. Their names are the ones people see in Finder.</summary>
    public const string MacScript = """
        LC_ALL=en_US.UTF-8; PATH=/usr/sbin:/usr/bin:/sbin:/bin; export LC_ALL PATH
        echo "packages=mac"
        for app in /Applications/*.app /Applications/*/*.app; do
          plist="$app/Contents/Info.plist"
          if [ -r "$plist" ]; then
            name=${app##*/}
            printf "%s\t%s\t\n" "${name%.app}" "$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$plist" 2>/dev/null | head -n 1)"
          fi
        done
        """;

    /// <summary>In a shell of its own, since the user's may not be a POSIX one.</summary>
    public static string LinuxCommand { get; } = $"sh -c '{LinuxScript.ReplaceLineEndings("\n").Replace("'", "'\\''", StringComparison.Ordinal)}'";

    /// <returns>Null when no package manager answered, which isn't the same as nothing being installed.</returns>
    public static IReadOnlyList<SoftwareEntry>? Read(string output)
    {
        var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).SkipWhile(l => !l.StartsWith("packages=", StringComparison.Ordinal)).ToList();
        if (lines.Count == 0)
        {
            return null;
        }

        var entries = lines[0] == "packages=apk" ? ReadApk(lines.Skip(1)) : lines.Skip(1).Select(l => l.Split('\t')).Where(p => p.Length >= 2).Select(p => Create(p[0], p[1], p.ElementAtOrDefault(2)));
        return Distinct(entries);
    }

    public static IReadOnlyList<SoftwareEntry> Distinct(IEnumerable<SoftwareEntry?> entries) => [.. entries.OfType<SoftwareEntry>().Distinct().Take(MaxEntries)];

    public static SoftwareEntry? Create(string? name, string? version, string? publisher) =>
        Known(name) is { } known ? new SoftwareEntry(known, Known(version), Known(EmailAddress().Replace(publisher ?? string.Empty, string.Empty))) : null;

    public static ReportSoftwareRequest Report(string externalId, IReadOnlyList<SoftwareEntry> software) => new()
    {
        ExternalId = externalId,
        Software = [.. software.Select(s => new DiscoveredSoftware { Name = s.Name, Version = s.Version, Publisher = s.Publisher })],
    };

    private static IEnumerable<SoftwareEntry?> ReadApk(IEnumerable<string> lines)
    {
        string? name = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("name=", StringComparison.Ordinal))
            {
                name = line["name=".Length..];
            }
            else if (line.StartsWith("version=", StringComparison.Ordinal))
            {
                yield return Create(name, line["version=".Length..], null);
            }
        }
    }

    private static string? Known(string? value) => value?.Trim() is { Length: > 0 } text && text != "(none)" ? text : null;

    /// <summary>A maintainer's address is of no use here, and it can be a person's.</summary>
    [GeneratedRegex(@"<[^<>]*>|\S+@\S+")]
    private static partial Regex EmailAddress();
}

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;
using System.Text.RegularExpressions;
using MailKit.Net.Imap;
using MailKit.Security;
using Noetrum.Modules.EmailIntake.Application;

namespace Noetrum.Modules.EmailIntake.Tests;

/// <summary>A message on the fake server: its body structure as IMAP writes it, and the content of each section.</summary>
internal sealed record FakeMail(uint Uid, string Structure, Dictionary<string, string> Sections)
{
    public bool Seen { get; set; }

    public static FakeMail Text(uint uid, string headers, string body, string subtype = "plain", int? octets = null) =>
        new(uid, Part(subtype, octets ?? body.Length), new(StringComparer.Ordinal)
        {
            ["HEADER"] = $"{headers}\r\nContent-Type: text/{subtype}; charset=utf-8\r\n\r\n",
            // MailKit asks for a message with a single part as a whole.
            [""] = $"{headers}\r\nContent-Type: text/{subtype}; charset=utf-8\r\n\r\n{body}",
        });

    public static string Part(string subtype, int octets) =>
        $"""("text" "{subtype}" ("charset" "utf-8") NIL NIL "8bit" {octets.ToString(CultureInfo.InvariantCulture)} 1)""";
}

/// <summary>Just enough IMAP, in memory, for the commands intake sends.</summary>
internal sealed partial class FakeImapServer : IImapConnector
{
    public List<FakeMail> Mail { get; } = [];

    public uint UidValidity { get; set; } = 77;

    public bool ReadOnly { get; set; }

    public bool RefuseSignIn { get; set; }

    public int Connections { get; private set; }

    public ConcurrentQueue<string> Commands { get; } = new();

    public async Task ConnectAsync(ImapClient client, ImapMailboxOptions settings, CancellationToken cancellationToken)
    {
        Connections++;
        var toServer = new Pipe();
        var toClient = new Pipe();
        _ = ServeAsync(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await client.ConnectAsync(new Duplex(toClient.Reader.AsStream(), toServer.Writer.AsStream()), settings.Host, settings.Port, SecureSocketOptions.None, cancellationToken);
    }

    private async Task ServeAsync(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, Encoding.Latin1);
        await using var writer = new StreamWriter(output, Encoding.Latin1) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("* OK ready");
        while (await reader.ReadLineAsync() is { } line)
        {
            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var command = line[(space + 1)..];
            Commands.Enqueue(command);
            await writer.WriteAsync(Answer(command) + $"{line[..space]} {Status(command)}\r\n");
            if (command == "LOGOUT")
            {
                return;
            }
        }
    }

    private string Status(string command) =>
        command.StartsWith("LOGIN", StringComparison.Ordinal) && RefuseSignIn ? "NO [AUTHENTICATIONFAILED] Invalid credentials"
        : command.StartsWith("SELECT", StringComparison.Ordinal) ? $"OK [{(ReadOnly ? "READ-ONLY" : "READ-WRITE")}] done"
        : "OK done";

    private string Answer(string command)
    {
        if (command.StartsWith("CAPABILITY", StringComparison.Ordinal))
        {
            return "* CAPABILITY IMAP4rev1\r\n";
        }

        if (command.StartsWith("LIST", StringComparison.Ordinal))
        {
            var name = command.Contains("Tickets", StringComparison.Ordinal) ? "Tickets" : command.Contains("INBOX", StringComparison.Ordinal) ? "INBOX" : "";
            return $"* LIST () \"/\" \"{name}\"\r\n";
        }

        if (command.StartsWith("SELECT", StringComparison.Ordinal))
        {
            return $"* FLAGS (\\Seen \\Deleted)\r\n* {Mail.Count} EXISTS\r\n* 0 RECENT\r\n* OK [UIDVALIDITY {UidValidity}] ids\r\n* OK [PERMANENTFLAGS (\\Seen \\Deleted)] flags\r\n";
        }

        if (command.StartsWith("UID SEARCH", StringComparison.Ordinal))
        {
            return $"* SEARCH{string.Concat(Mail.Where(m => !m.Seen).Select(m => $" {m.Uid}"))}\r\n";
        }

        if (command.StartsWith("UID STORE", StringComparison.Ordinal))
        {
            Named(command).ForEach(m => m.Seen |= command.Contains("+FLAGS.SILENT (\\Seen)", StringComparison.Ordinal));
            return string.Empty;
        }

        return command.StartsWith("UID FETCH", StringComparison.Ordinal) ? string.Concat(Named(command).Select(m => Fetch(m, command))) : string.Empty;
    }

    private List<FakeMail> Named(string command)
    {
        var uids = command.Split(' ')[2].Split(',').SelectMany(range =>
        {
            var ends = range.Split(':').Select(n => uint.Parse(n, CultureInfo.InvariantCulture)).ToList();
            return Mail.Where(m => m.Uid >= ends.Min() && m.Uid <= ends.Max());
        }).ToHashSet();
        return [.. Mail.Where(uids.Contains)];
    }

    private string Fetch(FakeMail mail, string command)
    {
        var items = new List<string> { $"UID {mail.Uid}" };
        if (command.Contains("BODYSTRUCTURE", StringComparison.Ordinal))
        {
            items.Add("INTERNALDATE \"25-Dec-2026 08:59:00 +0000\"");
            items.Add($"BODYSTRUCTURE {mail.Structure}");
        }

        foreach (Match match in SectionPattern().Matches(command))
        {
            // Without PEEK, reading marks the message read before it's processed.
            mail.Seen |= !match.Groups["peek"].Success;
            var section = match.Groups["section"].Value;
            var content = mail.Sections.GetValueOrDefault(section, string.Empty);
            var partial = string.Empty;
            if (match.Groups["count"].Success)
            {
                var count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
                content = content[..Math.Min(count, content.Length)];
                partial = "<0>";
            }

            items.Add($"BODY[{section}]{partial} {{{content.Length}}}\r\n{content}");
        }

        return $"* {Mail.IndexOf(mail) + 1} FETCH ({string.Join(' ', items)})\r\n";
    }

    [GeneratedRegex(@"BODY(?<peek>\.PEEK)?\[(?<section>[^\]]*)\](?:<0\.(?<count>\d+)>)?")]
    private static partial Regex SectionPattern();

    private sealed class Duplex(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override bool CanTimeout => true;

        public override int ReadTimeout { get; set; }

        public override int WriteTimeout { get; set; }

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => write.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => write.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => read.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => write.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                read.Dispose();
                write.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

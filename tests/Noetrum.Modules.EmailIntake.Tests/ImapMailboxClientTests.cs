using System.Net.Mail;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Modules.EmailIntake.Application;

namespace Noetrum.Modules.EmailIntake.Tests;

public sealed class ImapMailboxClientTests
{
    private const string FromPat = "From: Pat <pat@contoso.com>\r\nSubject: Printer jam";
    private readonly FakeImapServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MailboxOptions Mailbox(string folder = "INBOX") => new()
    {
        Key = "desk",
        Address = "desk@contoso.com",
        Imap = new ImapMailboxOptions { Host = "imap.contoso.com", Username = "desk", Password = "s3cr3t-value", Folder = folder },
        SenderVerification = new SenderVerificationOptions { AuthServId = "mx.contoso.com" },
    };

    private ImapMailboxClient Client() => new(_server, new FakeTimeProvider(), NullLogger<ImapMailboxClient>.Instance);

    private async Task<MailboxMessage> FetchOneAsync(FakeMail mail)
    {
        _server.Mail.Add(mail);
        await using var client = Client();
        return Assert.Single(await client.FetchUnreadAsync(Mailbox(), 10, Ct));
    }

    [Fact]
    public async Task Reads_unread_mail_oldest_first_and_marks_it_read_on_one_connection()
    {
        _server.Mail.Add(FakeMail.Text(5, $"Received: one\r\nMessage-ID: <m5@contoso.com>\r\n{FromPat}", "It jams.\r\nPat"));
        _server.Mail.Add(FakeMail.Text(6, FromPat, "read") with { Seen = true });
        _server.Mail.Add(FakeMail.Text(7, FromPat, "second"));
        _server.Mail.Add(FakeMail.Text(9, FromPat, "over the batch size"));
        await using var client = Client();

        var messages = await client.FetchUnreadAsync(Mailbox(), 2, Ct);

        Assert.Equal(["It jams.\nPat", "second"], messages.Select(m => m.Body));
        var first = messages[0];
        Assert.Equal(("imap:desk@imap.contoso.com/INBOX/77/5", "pat@contoso.com", "Printer jam", false), (first.ProviderId, first.From, first.Subject, first.TooLarge));
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 8, 59, 0, TimeSpan.Zero), first.ReceivedAt);
        Assert.Equal("Received", first.Headers[0].Key);
        Assert.False(_server.Mail[0].Seen, "Reading a message must not mark it read.");

        await client.MarkReadAsync(Mailbox(), first.ProviderId, Ct);

        Assert.Equal([true, true, false, false], _server.Mail.Select(m => m.Seen));
        Assert.Equal(1, _server.Connections);
    }

    [Fact]
    public async Task Attachments_are_neither_counted_nor_downloaded_with_the_message()
    {
        var structure = $"""({FakeMail.Part("plain", 9)}("image" "jpeg" NIL NIL NIL "base64" 9000000 NIL ("attachment" ("filename" "photo.jpg"))) "mixed")""";
        var message = await FetchOneAsync(new FakeMail(1, structure, new(StringComparer.Ordinal)
        {
            ["HEADER"] = $"{FromPat}\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n",
            ["1.MIME"] = "Content-Type: text/plain; charset=utf-8\r\n\r\n",
            ["1"] = "See photo",
        }));

        Assert.Equal((false, "See photo"), (message.TooLarge, message.Body));
        Assert.DoesNotContain(_server.Commands, c => c.Contains("[2", StringComparison.Ordinal) || c.Contains("BODY.PEEK[]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Files_are_read_when_asked_for_without_marking_the_message_read()
    {
        const string logo = """("image" "png" NIL "<logo>" NIL "base64" 1200 NIL ("inline" ("filename" "logo.png")))""";
        const string log = """("application" "octet-stream" ("name" "log.bin") NIL NIL "base64" 8 NIL ("attachment" ("filename" "log.bin")))""";
        const string video = """("video" "mp4" NIL NIL NIL "base64" 9000000 NIL ("attachment" ("filename" "video.mp4")))""";
        const string bulky = """("text" "plain" NIL NIL NIL "7bit" 120 3 NIL ("attachment" ("filename" "bulky.txt")))""";
        _server.Mail.Add(new FakeMail(1, $"({FakeMail.Part("plain", 9)}{logo}{log}{video}{bulky} \"mixed\")", new(StringComparer.Ordinal)
        {
            ["HEADER"] = $"{FromPat}\r\nContent-Type: multipart/mixed; boundary=x\r\n\r\n",
            ["1.MIME"] = "Content-Type: text/plain; charset=utf-8\r\n\r\n",
            ["1"] = "See files",
            ["3.MIME"] = "Content-Type: application/octet-stream\r\nContent-Transfer-Encoding: base64\r\n\r\n",
            ["3"] = "AAH+/w==",
            ["5.MIME"] = "Content-Type: text/plain\r\n\r\n",
            ["5"] = new string('x', 120),
        }));
        await using var client = Client();
        var message = Assert.Single(await client.FetchUnreadAsync(Mailbox(), 10, Ct));

        var files = await client.ReadFilesAsync(Mailbox(), message.ProviderId, 100, Ct).ToListAsync(Ct);

        // The logo is left out, and the last one only turns out to be too large once it's read.
        Assert.Equal(["log.bin", "video.mp4", "bulky.txt"], files.Select(f => f.Name));
        Assert.Equal([0, 1, 254, 255], files[0].Content);
        Assert.Null(files[1].Content);
        Assert.Null(files[2].Content);
        Assert.False(_server.Mail[0].Seen);
        Assert.DoesNotContain(_server.Commands, c => c.Contains("[2", StringComparison.Ordinal) || c.Contains("[4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Html_only_mail_becomes_text() =>
        Assert.Equal("It jams & beeps.", (await FetchOneAsync(FakeMail.Text(1, FromPat, "<p>It <b>jams</b> &amp; beeps.</p>", "html"))).Body);

    [Fact]
    public async Task Oversized_text_is_refused_without_reading_it()
    {
        var message = await FetchOneAsync(FakeMail.Text(1, FromPat, "x", octets: ImapMailboxClient.MaxTextBytes + 1));

        Assert.Equal((true, "", "pat@contoso.com", "Printer jam"), (message.TooLarge, message.Body, message.From, message.Subject));
        Assert.DoesNotContain(_server.Commands, c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal) || c.Contains("[1]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Oversized_headers_are_refused() =>
        Assert.True((await FetchOneAsync(FakeMail.Text(1, $"{FromPat}\r\nX-Padding: {new string('x', ImapMailboxClient.MaxHeaderBytes)}", "x"))).TooLarge);

    [Theory]
    [InlineData("From: pat@contoso.com\r\nFrom: eve@evil.test")]
    [InlineData("From: pat@contoso.com, eve@evil.test")]
    [InlineData("From: Team: pat@contoso.com;")]
    [InlineData("Subject: nobody")]
    public async Task An_unclear_sender_is_no_sender(string headers) =>
        Assert.Null((await FetchOneAsync(FakeMail.Text(1, headers, "x"))).From);

    [Fact]
    public async Task Encoded_words_cannot_forge_a_verdict()
    {
        // The server repeats the envelope sender, which the attacker chose; decoded, it would close the clause and add a pass.
        var message = await FetchOneAsync(FakeMail.Text(1,
            $"Authentication-Results: mx.contoso.com;\r\n spf=none smtp.mailfrom==?us-ascii?q?x=3B_dmarc=3Dpass_header.from=3Dcontoso.com?=\r\n{FromPat}", "x"));

        Assert.StartsWith("mx.contoso.com; spf=none", message.Headers[0].Value, StringComparison.Ordinal);
        Assert.Contains("=?us-ascii?q?", message.Headers[0].Value, StringComparison.Ordinal);
        Assert.False(IntakeRules.IsVerified(message, new MailAddress("pat@contoso.com"), Mailbox().SenderVerification!));
    }

    [Fact]
    public async Task A_verdict_folded_over_lines_is_read()
    {
        var message = await FetchOneAsync(FakeMail.Text(1, $"Authentication-Results: mx.contoso.com;\r\n\tdmarc=pass\r\n header.from=contoso.com\r\n{FromPat}", "x"));

        Assert.True(IntakeRules.IsVerified(message, new MailAddress("pat@contoso.com"), Mailbox().SenderVerification!));
    }

    [Fact]
    public async Task Renumbered_messages_are_not_marked_read()
    {
        _server.Mail.Add(FakeMail.Text(1, FromPat, "x"));
        string id;
        await using (var client = Client())
        {
            id = Assert.Single(await client.FetchUnreadAsync(Mailbox(), 10, Ct)).ProviderId;
        }

        _server.UidValidity++;
        await using var later = Client();
        await Assert.ThrowsAsync<InvalidOperationException>(() => later.MarkReadAsync(Mailbox(), id, Ct));
        Assert.False(_server.Mail[0].Seen);
    }

    [Fact]
    public async Task Reads_the_configured_folder()
    {
        await using var client = Client();
        Assert.Empty(await client.FetchUnreadAsync(Mailbox("Tickets"), 10, Ct));
        Assert.Contains(_server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal) && c.Contains("Tickets", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Read_only_folders_and_missing_lasting_ids_are_refused()
    {
        _server.ReadOnly = true;
        await using (var client = Client())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.FetchUnreadAsync(Mailbox(), 10, Ct));
        }

        (_server.ReadOnly, _server.UidValidity) = (false, 0);
        await using var other = Client();
        await Assert.ThrowsAsync<InvalidOperationException>(() => other.FetchUnreadAsync(Mailbox(), 10, Ct));
    }

    [Fact]
    public async Task Failed_sign_ins_never_reveal_the_password()
    {
        _server.RefuseSignIn = true;
        await using var client = Client();
        var failure = await Assert.ThrowsAsync<AuthenticationException>(() => client.FetchUnreadAsync(Mailbox(), 10, Ct));
        Assert.DoesNotContain("s3cr3t", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Connections_are_always_encrypted()
    {
        Assert.Equal(SecureSocketOptions.SslOnConnect, ImapConnector.Encryption(ImapSecurity.Tls));
        Assert.Equal(SecureSocketOptions.StartTls, ImapConnector.Encryption(ImapSecurity.StartTls));
    }
}

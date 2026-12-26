using System.Net.Mail;
using Noetrum.Modules.EmailIntake.Application;

namespace Noetrum.Modules.EmailIntake.Tests;

public sealed class IntakeRulesTests
{
    private static readonly MailAddress Pat = new("pat@contoso.com");
    private static readonly HashSet<string> Ignored = new(["servicedesk@contoso.com"], StringComparer.OrdinalIgnoreCase);

    private static MailboxMessage Message(params (string Name, string Value)[] headers) =>
        new("id-1", "<m1@contoso.com>", "pat@contoso.com", "Printer jam", "It jams.", [.. headers.Select(h => new KeyValuePair<string, string>(h.Name, h.Value))],
            new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));

    private static readonly SenderVerificationOptions Topmost = new() { UseTopmostHeader = true };

    private const string ExchangePass = "spf=pass (sender IP is 192.0.2.1) smtp.mailfrom=contoso.com; dkim=pass (signature was verified) header.d=contoso.com;dmarc=pass action=none header.from=contoso.com;compauth=pass reason=100";

    [Fact]
    public void Ordinary_mail_passes_the_loop_guard()
    {
        Assert.Null(IntakeRules.LoopReason(Message(("Auto-Submitted", "no")), Pat, Ignored));
    }

    [Theory]
    [InlineData("Auto-Submitted", "auto-replied")]
    [InlineData("Auto-Submitted", "auto-generated")]
    [InlineData("X-Autoreply", "yes")]
    [InlineData("X-Autorespond", "x")]
    [InlineData("Precedence", "bulk")]
    [InlineData("Precedence", " JUNK ")]
    [InlineData("List-Id", "<team.lists.contoso.com>")]
    [InlineData("List-Unsubscribe", "<mailto:x@contoso.com>")]
    [InlineData("Return-Path", "<>")]
    public void Automatic_bulk_and_bounce_mail_is_ignored(string header, string value)
    {
        Assert.NotNull(IntakeRules.LoopReason(Message((header, value)), Pat, Ignored));
    }

    [Theory]
    [InlineData("ServiceDesk@contoso.com")]
    [InlineData("MAILER-DAEMON@contoso.com")]
    [InlineData("postmaster@contoso.com")]
    public void Our_own_mail_and_bounces_are_ignored(string from)
    {
        Assert.NotNull(IntakeRules.LoopReason(Message(), new MailAddress(from), Ignored));
    }

    [Fact]
    public void Exchange_dmarc_pass_for_the_senders_domain_verifies()
    {
        Assert.True(IntakeRules.IsVerified(Message(("Authentication-Results", ExchangePass)), Pat, Topmost));
    }

    [Fact]
    public void With_no_verification_setting_nothing_verifies()
    {
        Assert.False(IntakeRules.IsVerified(Message(("Authentication-Results", ExchangePass)), Pat, new SenderVerificationOptions()));
    }

    [Theory]
    // A verdict inside another clause's value, a comment or a quoted string isn't the DMARC verdict.
    [InlineData("mx.contoso.com; spf=pass smtp.mailfrom=dmarc=pass@evil.example; dmarc=fail header.from=contoso.com")]
    [InlineData("mx.contoso.com; dkim=pass header.d=evil.example header.b=header.from=contoso.com; dmarc=pass header.from=evil.example")]
    [InlineData("mx.contoso.com; dmarc=fail (dmarc=pass header.from=contoso.com) header.from=contoso.com")]
    [InlineData("mx.contoso.com; dmarc=fail reason=\"dmarc=pass; header.from=contoso.com\" header.from=contoso.com")]
    // Two DMARC verdicts, a repeated property, or a malformed header are refused rather than guessed at.
    [InlineData("mx.contoso.com; dmarc=fail header.from=contoso.com; dmarc=pass header.from=contoso.com")]
    [InlineData("mx.contoso.com; dmarc=pass header.from=contoso.com; dmarc=fail header.from=contoso.com")]
    [InlineData("mx.contoso.com; dmarc=pass header.from=evil.example header.from=contoso.com")]
    [InlineData("mx.contoso.com; dmarc=pass header.from=contoso.com header.from=evil.example")]
    [InlineData("mx.contoso.com; dmarc=pass header.from=contoso.com (unclosed")]
    [InlineData("mx.contoso.com; dmarc=pass header.from=contoso.com stray")]
    [InlineData("mx.contoso.com dmarc=pass header.from=contoso.com")]
    public void Only_the_dmarc_clauses_own_verdict_and_domain_count(string results)
    {
        Assert.False(IntakeRules.IsVerified(Message(("Authentication-Results", results)), Pat, new SenderVerificationOptions { AuthServId = "mx.contoso.com" }));
    }

    [Theory]
    [InlineData("mx.contoso.com; dkim=pass reason=\"2048-bit key; good\" header.d=contoso.com; dmarc=pass (p=reject dis=none) header.from=contoso.com")]
    [InlineData("mx.contoso.com 1; dmarc/1=PASS header.from=Contoso.com.")]
    [InlineData("mx.contoso.com;dmarc=pass(p=reject)header.from=contoso.com")]
    public void Well_formed_headers_with_comments_quotes_and_versions_verify(string results)
    {
        Assert.True(IntakeRules.IsVerified(Message(("Authentication-Results", results)), Pat, new SenderVerificationOptions { AuthServId = "mx.contoso.com" }));
    }

    [Theory]
    [InlineData("dmarc=fail action=none header.from=contoso.com")]
    [InlineData("dmarc=bestguesspass action=none header.from=contoso.com")]
    [InlineData("dmarc=none action=none header.from=contoso.com")]
    [InlineData("dmarc=pass action=none header.from=attacker.example")]
    [InlineData("dmarc=pass action=none")]
    [InlineData("compauth=pass reason=100 header.from=contoso.com")]
    public void Anything_short_of_dmarc_pass_for_the_senders_domain_is_unverified(string results)
    {
        Assert.False(IntakeRules.IsVerified(Message(("Authentication-Results", results)), Pat, Topmost));
    }

    [Fact]
    public void Only_the_topmost_header_counts_so_a_forged_one_below_it_is_ignored()
    {
        var forgedBelow = Message(("Authentication-Results", "dmarc=fail action=none header.from=contoso.com"), ("Authentication-Results", ExchangePass));
        Assert.False(IntakeRules.IsVerified(forgedBelow, Pat, Topmost));
    }

    [Fact]
    public void With_an_authserv_id_only_that_servers_header_counts()
    {
        var options = new SenderVerificationOptions { AuthServId = "mx.contoso.com" };
        var forgedOnTop = Message(
            ("Authentication-Results", "attacker.example; dmarc=pass header.from=contoso.com"),
            ("Authentication-Results", "mx.contoso.com; spf=fail smtp.mailfrom=contoso.com; dmarc=fail header.from=contoso.com"));
        Assert.False(IntakeRules.IsVerified(forgedOnTop, Pat, options));

        var genuine = Message(("Authentication-Results", "MX.contoso.com 1; dkim=pass header.d=contoso.com; dmarc=pass (p=reject) header.from=contoso.com"));
        Assert.True(IntakeRules.IsVerified(genuine, Pat, options));

        // Exchange's header has no authserv-id, so it never matches one.
        Assert.False(IntakeRules.IsVerified(Message(("Authentication-Results", ExchangePass)), Pat, options));
    }

    [Fact]
    public void Composite_auth_and_exchange_internal_mail_count_only_when_turned_on()
    {
        var compauth = Message(("Authentication-Results", "dmarc=none action=none header.from=contoso.com;compauth=pass reason=703"));
        Assert.False(IntakeRules.IsVerified(compauth, Pat, Topmost));
        Assert.True(IntakeRules.IsVerified(compauth, Pat, new SenderVerificationOptions { UseTopmostHeader = true, AcceptCompositeAuthPass = true }));

        // Composite auth still needs the DMARC clause to name the sender's domain.
        var otherDomain = Message(("Authentication-Results", "dmarc=none action=none header.from=evil.example;compauth=pass reason=703"));
        Assert.False(IntakeRules.IsVerified(otherDomain, Pat, new SenderVerificationOptions { UseTopmostHeader = true, AcceptCompositeAuthPass = true }));

        var internalMail = Message(("X-MS-Exchange-Organization-AuthAs", "Internal"));
        Assert.False(IntakeRules.IsVerified(internalMail, Pat, new SenderVerificationOptions()));
        Assert.True(IntakeRules.IsVerified(internalMail, Pat, new SenderVerificationOptions { TrustExchangeInternal = true }));
        Assert.False(IntakeRules.IsVerified(Message(("X-MS-Exchange-Organization-AuthAs", "Anonymous")), Pat, new SenderVerificationOptions { TrustExchangeInternal = true }));
    }

    [Fact]
    public void Missing_results_are_unverified_unless_unverified_senders_are_allowed()
    {
        Assert.False(IntakeRules.IsVerified(Message(), Pat, new SenderVerificationOptions()));
        Assert.True(IntakeRules.IsVerified(Message(), Pat, new SenderVerificationOptions { AllowUnverifiedSenders = true }));
    }

    [Theory]
    [InlineData("RE: [INC000123] VPN drops", "INC000123")]
    [InlineData("Fwd: [req000045] Laptop", "req000045")]
    [InlineData("INC000123 without brackets", null)]
    [InlineData("[INC] no digits", null)]
    public void Replies_are_matched_by_the_number_in_brackets(string subject, string? number)
    {
        Assert.Equal(number, IntakeRules.ReferencedNumber(subject));
    }

    [Theory]
    [InlineData("Thanks, that worked.\r\n\r\nOn Mon, 21 Dec 2026 at 10:00, Noetrum <sd@contoso.com> wrote:\r\n> Please restart.", "Thanks, that worked.")]
    [InlineData("Still broken.\n\nFrom: Noetrum <sd@contoso.com>\nSent: Monday\nSubject: [INC000001]", "Still broken.")]
    [InlineData("Yes\n-----Original Message-----\nold", "Yes")]
    [InlineData("Done\n________________________________\nFrom: x", "Done")]
    [InlineData("Ok\n> quoted\n> more", "Ok")]
    [InlineData("> only quoted", "> only quoted")]
    public void Replies_keep_only_the_new_text(string body, string expected)
    {
        Assert.Equal(expected, IntakeRules.NewText(body));
    }

    [Fact]
    public void Message_keys_and_ids_are_stable_and_time_ordered()
    {
        var message = Message();
        var key = IntakeRules.MessageKey(message);
        Assert.Equal(64, key.Length);
        // Keyed by the mailbox's id, never the sender-chosen Message-ID.
        Assert.Equal(key, IntakeRules.MessageKey(message with { InternetMessageId = "<other@contoso.com>" }));
        Assert.NotEqual(key, IntakeRules.MessageKey(message with { ProviderId = "id-2" }));

        var id = IntakeRules.StableId(message.ReceivedAt, key);
        Assert.Equal(id, IntakeRules.StableId(message.ReceivedAt, key));
        Assert.Equal(7, id.Version);
        Assert.True(id.CompareTo(IntakeRules.StableId(message.ReceivedAt.AddSeconds(1), key)) < 0);
        Assert.NotEqual(id, IntakeRules.StableId(message.ReceivedAt, IntakeRules.MessageKey(message with { ProviderId = "id-2" })));
    }

    [Theory]
    [InlineData("plain", 10, false, "plain")]
    [InlineData("a\u0000b\u0007c", 10, false, "abc")]
    [InlineData("line\nbreak\ttab\r", 20, false, "linebreaktab")]
    [InlineData("line\r\nbreak\ttab", 20, true, "line\nbreak\ttab")]
    [InlineData("exactly10!", 10, false, "exactly10!")]
    [InlineData("eleven chars", 10, false, "eleven ch…")]
    [InlineData("12345678\uD83D\uDE00x", 10, false, "12345678…")]
    [InlineData("1234567\uD83D\uDE00xy", 10, false, "1234567\uD83D\uDE00…")]
    public void Clean_text_is_safe_to_store_and_cut_between_whole_characters(string text, int max, bool multiline, string expected)
    {
        Assert.Equal(expected, IntakeRules.Clean(text, max, multiline));
    }

    [Fact]
    public void Unpaired_surrogates_are_dropped()
    {
        // Built at run time: attribute arguments can't carry unpaired surrogates.
        var text = string.Concat("lone", ((char)0xD83D).ToString(), " surrogate", ((char)0xDE00).ToString());
        Assert.Equal("lone surrogate", IntakeRules.Clean(text, 30));
    }

    [Theory]
    [InlineData("pat@contoso.com", true)]
    [InlineData("Pat <pat@contoso.com>", true)]
    [InlineData("", false)]
    [InlineData("not an address", false)]
    public void Senders_must_be_usable_addresses(string from, bool usable)
    {
        Assert.Equal(usable, IntakeRules.Sender(from) is not null);
    }
}

namespace Noetrum.Modules.EmailIntake.Tests;

public sealed class EmailIntakeOptionsTests
{
    private static GraphMailboxOptions Graph => new() { TenantId = "t", ClientId = "c", ClientSecret = "s" };

    private static ImapMailboxOptions Imap => new() { Host = "imap.contoso.com", Username = "desk", Password = "p" };

    private static bool Valid(GraphMailboxOptions? graph, ImapMailboxOptions? imap, SenderVerificationOptions? verification = null) =>
        new MailboxOptions { Key = "desk", Address = "desk@contoso.com", Graph = graph, Imap = imap, SenderVerification = verification }.IsValid();

    [Fact]
    public void A_mailbox_is_read_one_way()
    {
        Assert.True(Valid(Graph, null));
        Assert.True(Valid(null, Imap, new()));
        Assert.False(Valid(null, null, new()));
        Assert.False(Valid(Graph, Imap, new()));
    }

    [Fact]
    public void Imap_mailboxes_need_their_own_sender_verification() => Assert.False(Valid(null, Imap));

    [Fact]
    public void Incomplete_imap_settings_are_refused()
    {
        Action<ImapMailboxOptions>[] mistakes =
        [
            o => o.Host = "", o => o.Host = "imap://contoso.com", o => o.Port = 0, o => o.Security = (ImapSecurity)9,
            o => o.Username = "", o => o.Password = "", o => o.Folder = " ",
        ];
        Assert.All(mistakes, change =>
        {
            var imap = Imap;
            change(imap);
            Assert.False(Valid(null, imap, new()));
        });
    }

    [Fact]
    public void A_mailbox_that_trusts_any_sender_is_noticed()
    {
        var options = new EmailIntakeOptions { Mailboxes = [new() { SenderVerification = new() { AllowUnverifiedSenders = true } }] };
        Assert.True(options.AllowsUnverifiedSenders);
        Assert.False(new EmailIntakeOptions { Mailboxes = [new()] }.AllowsUnverifiedSenders);
    }
}

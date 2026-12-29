using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Noetrum.Modules.Integrations.Application;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Integrations.Tests;

public sealed class WebhookTargetsTests
{
    private static readonly IReadOnlyList<IPNetwork> None = [];

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.5.4")]
    [InlineData("192.168.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::")]
    [InlineData("2001:0:a00:1::")]
    [InlineData("::127.0.0.1")]
    [InlineData("::10.0.0.1")]
    [InlineData("fec0::1")]
    [InlineData("192.88.99.1")]
    [InlineData("3fff::1")]
    [InlineData("5f00::1")]
    public void Private_and_reserved_addresses_are_blocked(string address) =>
        Assert.False(WebhookTargets.IsAllowed(IPAddress.Parse(address), None));

    [Theory]
    [InlineData("93.184.215.14")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700::1111")]
    public void Public_addresses_are_allowed(string address) =>
        Assert.True(WebhookTargets.IsAllowed(IPAddress.Parse(address), None));

    [Fact]
    public void Operators_can_allow_internal_ranges()
    {
        var allowed = WebhookTargets.ParseNetworks(["10.20.0.0/16"]);
        Assert.True(WebhookTargets.IsAllowed(IPAddress.Parse("10.20.1.2"), allowed));
        Assert.True(WebhookTargets.IsAllowed(IPAddress.Parse("::ffff:10.20.1.2"), allowed));
        Assert.False(WebhookTargets.IsAllowed(IPAddress.Parse("10.21.1.2"), allowed));
    }

    [Theory]
    [InlineData("https://hooks.example.com/x", true)]
    [InlineData("https://hooks.example.com:8443/x?a=1", true)]
    [InlineData("http://hooks.example.com/x", false)]
    [InlineData("ftp://hooks.example.com/x", false)]
    [InlineData("https://user:pw@hooks.example.com/x", false)]
    [InlineData("https://hooks.example.com/x#frag", false)]
    [InlineData("https://10.0.0.5/x", false)]
    [InlineData("https://[::1]/x", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData("https://localhost./x", false)]
    [InlineData("https://api.localhost/x", false)]
    [InlineData("/relative", false)]
    [InlineData("", false)]
    public void Urls_are_checked_when_saved(string url, bool valid) =>
        Assert.Equal(valid, WebhookTargets.TryValidateUrl(url, allowInsecure: false, None, out _, out _));

    [Fact]
    public void Http_is_only_for_development()
    {
        Assert.True(WebhookTargets.TryValidateUrl("http://hooks.example.com/x", allowInsecure: true, None, out var url, out _));
        Assert.Equal("http://hooks.example.com/x", url);
    }

    [Fact]
    public async Task Connections_to_blocked_addresses_are_refused_after_resolution()
    {
        var context = CreateContext("127.0.0.1", 9);
        await Assert.ThrowsAsync<HttpRequestException>(async () => await WebhookDeliveryWorker.ConnectAsync(context, None, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Allowed_private_networks_can_be_reached()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var context = CreateContext("127.0.0.1", port);

        await using var stream = await WebhookDeliveryWorker.ConnectAsync(context, WebhookTargets.ParseNetworks(["127.0.0.0/8"]), TestContext.Current.CancellationToken);
        Assert.True(stream.CanWrite);
    }

    // SocketsHttpConnectionContext has no public constructor; the handler creates it per connection.
    private static SocketsHttpConnectionContext CreateContext(string host, int port)
    {
        var constructor = typeof(SocketsHttpConnectionContext).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Single();
        return (SocketsHttpConnectionContext)constructor.Invoke([new DnsEndPoint(host, port), new HttpRequestMessage()]);
    }
}

public sealed class WebhookSignaturesTests
{
    [Fact]
    public void Signatures_match_the_standard_webhooks_test_vector() =>
        Assert.Equal(
            "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=",
            WebhookSignatures.Sign("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330, """{"test": 2432232314}"""));

    [Fact]
    public void Secrets_are_random_and_prefixed()
    {
        var a = WebhookSignatures.NewSecret();
        Assert.StartsWith(WebhookSignatures.SecretPrefix, a, StringComparison.Ordinal);
        Assert.Equal(32, Convert.FromBase64String(a[WebhookSignatures.SecretPrefix.Length..]).Length);
        Assert.NotEqual(a, WebhookSignatures.NewSecret());
    }
}

public sealed class PublicEventsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_allowlisted_fields_are_published()
    {
        var id = Guid.NewGuid();
        var message = new OutboxMessage(Guid.NewGuid(), "workitem.updated", $$$"""{"id":"{{{id}}}","typeKey":"incident","changedFields":["title"],"title":"Secret","cause":{"automationRule":"escalate","depth":2}}""", Now);

        var evt = PublicEvents.From(message, Now);

        Assert.NotNull(evt);
        Assert.Equal(message.Id, evt.Id);
        Assert.Equal($"workitems/{id:D}", evt.Subject);
        Assert.Equal(["id", "typeKey", "changedFields", "automationRule"], evt.Data.Select(p => p.Key));
        Assert.Equal("escalate", evt.Data["automationRule"]!.GetValue<string>());
    }

    [Fact]
    public void Note_events_never_carry_the_note_text()
    {
        var id = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var message = new OutboxMessage(Guid.NewGuid(), "workitem.note_added",
            $$$"""{"id":"{{{id}}}","noteId":"{{{noteId}}}","typeKey":"incident","visibility":"Internal","authorId":"{{{Guid.NewGuid()}}}","body":"Secret"}""", Now);

        var evt = PublicEvents.From(message, Now);

        Assert.NotNull(evt);
        Assert.Equal(["id", "typeKey", "noteId", "visibility"], evt.Data.Select(p => p.Key));
    }

    [Theory]
    [InlineData("workitem.approval_requested")]
    [InlineData("workitem.approval_decided")]
    [InlineData("workitem.approval_completed")]
    public void Approval_events_never_carry_who_approves_or_asked(string type)
    {
        var id = Guid.NewGuid();
        var approvalId = Guid.NewGuid();
        var message = new OutboxMessage(Guid.NewGuid(), type,
            $$$"""{"id":"{{{id}}}","approvalId":"{{{approvalId}}}","typeKey":"change","status":"Pending","stage":1,"approverIds":["{{{Guid.NewGuid()}}}"],"actorId":"{{{Guid.NewGuid()}}}","requestedById":"{{{Guid.NewGuid()}}}"}""", Now);

        var evt = PublicEvents.From(message, Now);

        Assert.NotNull(evt);
        Assert.Equal($"workitems/{id:D}", evt.Subject);
        Assert.Equal(["id", "typeKey", "approvalId", "status", "stage"], evt.Data.Select(p => p.Key));
    }

    [Theory]
    [InlineData("workitem.deleted", """{"id":"6f9619ff-8b86-d011-b42d-00cf4fc964ff"}""")]
    [InlineData("workitem.created", """not json""")]
    [InlineData("workitem.created", """{"typeKey":"incident"}""")]
    [InlineData("workitem.created", """{"id":"not-a-guid"}""")]
    [InlineData("workitem.created", """[1]""")]
    public void Unknown_or_unreadable_messages_are_not_published(string type, string payload) =>
        Assert.Null(PublicEvents.From(new OutboxMessage(Guid.NewGuid(), type, payload, Now), Now));

    [Fact]
    public void Automation_calls_go_to_their_webhook_and_never_to_every_subscriber()
    {
        var webhook = Guid.NewGuid();
        var call = new OutboxMessage(Guid.NewGuid(), "automation.webhook",
            $$$"""{"id":"{{{Guid.NewGuid()}}}","typeKey":"incident","webhookId":"{{{webhook}}}","cause":{"automationRule":"tell_ops","depth":1}}""", Now);

        Assert.Equal(webhook, PublicEvents.TargetWebhook(call));
        var evt = PublicEvents.From(call, Now);
        Assert.NotNull(evt);
        Assert.Equal(["id", "typeKey", "automationRule"], evt.Data.Select(p => p.Key));

        // Unreadable targets match no webhook rather than all of them; other events have no target.
        Assert.Equal(Guid.Empty, PublicEvents.TargetWebhook(new OutboxMessage(Guid.NewGuid(), "automation.webhook", """{"id":"x"}""", Now)));
        Assert.Equal(Guid.Empty, PublicEvents.TargetWebhook(new OutboxMessage(Guid.NewGuid(), "automation.webhook", "not json", Now)));
        Assert.Null(PublicEvents.TargetWebhook(new OutboxMessage(Guid.NewGuid(), "workitem.created", $$$"""{"webhookId":"{{{webhook}}}"}""", Now)));
    }

    [Fact]
    public void Events_become_cloud_events()
    {
        var evt = new PublishedEvent(Guid.NewGuid(), "workitem.created", "workitems/x", Now, Now, new System.Text.Json.Nodes.JsonObject { ["id"] = "x" });
        var cloudEvent = PublicEvents.ToCloudEvent(evt, "/noetrum");

        Assert.Equal("1.0", cloudEvent["specversion"]!.GetValue<string>());
        Assert.Equal(evt.Id.ToString("D"), cloudEvent["id"]!.GetValue<string>());
        Assert.Equal("/noetrum", cloudEvent["source"]!.GetValue<string>());
        Assert.Equal("2026-12-25T12:00:00.0000000+00:00", cloudEvent["time"]!.GetValue<string>());
        Assert.Equal("x", cloudEvent["data"]!["id"]!.GetValue<string>());
    }
}

public sealed class WebhookBackoffTests
{
    [Fact]
    public void Retries_back_off_exponentially_up_to_the_cap()
    {
        var settings = new WebhookOptions { RetryBaseDelay = TimeSpan.FromSeconds(30), RetryMaxDelay = TimeSpan.FromMinutes(5) };
        Assert.Equal(TimeSpan.FromSeconds(30), WebhookDeliveryWorker.Backoff(1, settings));
        Assert.Equal(TimeSpan.FromSeconds(60), WebhookDeliveryWorker.Backoff(2, settings));
        Assert.Equal(TimeSpan.FromSeconds(240), WebhookDeliveryWorker.Backoff(4, settings));
        Assert.Equal(TimeSpan.FromMinutes(5), WebhookDeliveryWorker.Backoff(5, settings));
        Assert.Equal(TimeSpan.FromMinutes(5), WebhookDeliveryWorker.Backoff(50, settings));
    }

    [Fact]
    public void Failures_dead_letter_only_without_a_retry_time()
    {
        var delivery = new WebhookDelivery(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "workitem.created", DateTimeOffset.UnixEpoch);
        delivery.Failed(500, new string('x', 2000), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMinutes(1));
        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(WebhookDelivery.MaxErrorLength, delivery.LastError?.Length);

        delivery.Failed(500, "again", DateTimeOffset.UnixEpoch, retryAt: null);
        Assert.Equal(WebhookDeliveryStatus.DeadLettered, delivery.Status);
        Assert.Equal(2, delivery.Attempts);

        delivery.Redeliver(DateTimeOffset.UnixEpoch);
        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(0, delivery.Attempts);
    }
}

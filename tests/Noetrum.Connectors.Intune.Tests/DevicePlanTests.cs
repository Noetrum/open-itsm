using Noetrum.Client.Models;

namespace Noetrum.Connectors.Intune.Tests;

public sealed class DevicePlanTests
{
    private const string User = "aaaaaaaa-1111-1111-1111-111111111111";

    private static readonly string[] LeftOut = ["phone_number", "mac_address", "disk_gb"];

    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static IntuneDevice Laptop(string id, string? serial, string model = "Latitude 7450") => new(
        id, User, $"LT-{id}", "company", Now, "Windows", "10.0.26100.1", serial, "Dell Inc.", model, null, null, "AABBCCDDEEFF", 511_000_000_000);

    private static DevicePlan Plan(IntuneDevice[] devices, bool personal = false, params string[] known) =>
        DevicePlan.Create(devices, new IntuneOptions { IncludePersonal = personal }, known);

    private static string? Field(CiBatchUpsertEntry entry, string key) => entry.Item!.Ext![key]?.ToString();

    [Fact]
    public void A_laptop_becomes_a_computer_with_what_Intune_knows()
    {
        var entry = Assert.Single(Plan([Laptop("a", " abc1234 ")]).Items);

        Assert.Equal(("serial:ABC1234", "computer", "LT-a"), (entry.ExternalId, entry.Item!.TypeKey, entry.Item.Name));
        Assert.Equal(
            ("ABC1234", "Dell Inc.", "Latitude 7450", "Windows", "10.0.26100.1", "AA:BB:CC:DD:EE:FF", "511"),
            (Field(entry, "serial_number"), Field(entry, "manufacturer"), Field(entry, "model"), Field(entry, "operating_system"), Field(entry, "os_version"), Field(entry, "mac_address"), Field(entry, "disk_gb")));
        Assert.Equal(User, entry.People!.AdditionalData["used_by"]);
        Assert.Null(entry.Item.Status);
    }

    [Fact]
    public void A_phone_becomes_a_mobile_device_and_blanks_and_hidden_numbers_are_left_out()
    {
        var phone = new IntuneDevice("p", "", "Ann's iPhone", "company", Now, "iOS", "19.1", "F2LXK1ABCD", "Apple", "iPhone 17", "35 123456 789012 3", "********89", "000000000000", 0);

        var entry = Assert.Single(Plan([phone]).Items);

        Assert.Equal("mobile_device", entry.Item!.TypeKey);
        Assert.Equal("351234567890123", Field(entry, "imei"));
        Assert.All(LeftOut, key => Assert.False(entry.Item.Ext!.Values.ContainsKey(key)));

        // Nobody in particular uses it, which clears whoever did.
        Assert.Null(entry.People!.AdditionalData["used_by"]);
    }

    [Fact]
    public void A_device_enrolled_again_stays_the_same_item()
    {
        var old = Laptop("old", "ABC1234") with { LastSyncDateTime = Now.AddDays(-40), UserId = null };

        var plan = Plan([old, Laptop("new", "abc1234")], known: "serial:ABC1234");

        Assert.Equal("LT-new", Assert.Single(plan.Items).Item!.Name);
        Assert.Equal((1, 0), (plan.Repeated, plan.Missing.Count));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("00000000")]
    [InlineData("Default string")]
    [InlineData("To Be Filled By O.E.M.")]
    public void Without_a_usable_serial_number_Intunes_id_is_used(string? serial)
    {
        var plan = Plan([Laptop("a", serial), Laptop("b", serial)]);

        Assert.Equal(["device:a", "device:b"], plan.Items.Select(i => i.ExternalId));
        Assert.All(plan.Items, i => Assert.False(i.Item!.Ext!.Values.ContainsKey("serial_number")));
    }

    [Fact]
    public void A_serial_number_shared_by_different_models_does_not_merge_them()
    {
        var plan = Plan([Laptop("a", "SAME-1"), Laptop("b", "SAME-1", "OptiPlex 7020")]);

        Assert.Equal(["device:a", "device:b"], plan.Items.Select(i => i.ExternalId));
    }

    [Fact]
    public void Ids_never_hold_characters_the_API_refuses() =>
        Assert.Equal("serial:AB%2F12%5C3", Assert.Single(Plan([Laptop("a", "AB/12\\3")]).Items).ExternalId);

    [Fact]
    public void Personal_devices_are_only_synced_when_asked()
    {
        var own = Laptop("own", "OWN-1234") with { ManagedDeviceOwnerType = "personal" };
        var unsaid = Laptop("unsaid", "UNSAID-1") with { ManagedDeviceOwnerType = "unknown" };

        Assert.Empty(Plan([own, unsaid]).Items);
        Assert.Equal(2, Plan([own, unsaid], personal: true).Items.Count);
        Assert.Equal(["serial:OWN-1234"], Plan([own], known: "serial:OWN-1234").Missing);
    }

    [Fact]
    public void A_device_whose_system_is_unknown_is_neither_synced_nor_missing()
    {
        var plan = Plan([Laptop("a", "ABC1234") with { OperatingSystem = "" }], known: ["serial:ABC1234", "serial:GONE"]);

        Assert.Empty(plan.Items);
        Assert.Equal(1, plan.Unknown);
        Assert.Equal(["serial:GONE"], plan.Missing);
    }

    [Fact]
    public void Long_or_missing_names_still_fit()
    {
        var plan = Plan([Laptop("a", "LONG-1") with { DeviceName = new string('x', 300) }, Laptop("b", "NONAME-1") with { DeviceName = "\u0007" }]);

        Assert.Equal([200, "Latitude 7450 NONAME-1".Length], plan.Items.Select(i => i.Item!.Name!.Length));
    }
}

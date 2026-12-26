using Noetrum.Authorization;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.People.Tests;

public sealed class SignInProfileTests
{
    private static readonly PeopleOptions Options = new();
    private static readonly SecurityOptions Security = new();

    private static SignInProfile? Profile(string? subject, bool service = false, params (string, string)[] claims)
    {
        var all = claims.ToList();
        if (subject is not null)
        {
            all.Add(("sub", subject));
        }

        if (service)
        {
            // Entra ID marks app-only (client credentials) tokens this way.
            all.Add(("idtyp", "app"));
        }

        return SignInProfile.From(Tokens.User([.. all]), Options, Security);
    }

    [Fact]
    public void Anonymous_has_no_profile() =>
        Assert.Null(SignInProfile.From(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity()), Options, Security));

    [Fact]
    public void Reads_issuer_name_email_and_groups()
    {
        var profile = Profile("u1", false, ("iss", "https://idp/realms/x"), ("name", " Alice A "), ("email", "alice@example.test"), ("groups", "g1"), ("groups", "g2"))!;

        Assert.Equal("https://idp/realms/x", profile.Issuer);
        Assert.Equal("u1", profile.Subject);
        Assert.Equal("Alice A", profile.DisplayName);
        Assert.Equal("alice@example.test", profile.Email);
        Assert.Equal(["g1", "g2"], profile.Groups.Order(StringComparer.Ordinal));
        Assert.True(profile.GroupsComplete);
        Assert.Equal(PersonKind.Person, profile.Kind);
    }

    [Fact]
    public void An_address_counts_as_verified_only_when_the_provider_says_so()
    {
        Assert.True(Profile("u1", false, ("email", "a@example.test"), ("email_verified", "true"))!.EmailVerified);
        Assert.True(Profile("u1", false, ("email", "a@example.test"), ("email_verified", "True"))!.EmailVerified);
        Assert.False(Profile("u1", false, ("email", "a@example.test"), ("email_verified", "false"))!.EmailVerified);
        Assert.False(Profile("u1", false, ("email", "a@example.test"), ("email_verified", "yes"))!.EmailVerified);
        Assert.False(Profile("u1", false, ("email", "a@example.test"))!.EmailVerified);
        Assert.False(Profile("u1", false, ("email", "not-an-address"), ("email_verified", "true"))!.EmailVerified);
    }

    [Fact]
    public void Display_name_falls_back_to_username_then_subject()
    {
        Assert.Equal("alice", Profile("u1", false, ("preferred_username", "alice"))!.DisplayName);
        Assert.Equal("u1", Profile("u1")!.DisplayName);
        Assert.Equal(string.Empty, Profile("u1")!.Issuer);
    }

    [Fact]
    public void Overlong_name_is_truncated_and_invalid_email_dropped()
    {
        var profile = Profile("u1", false, ("name", new string('x', 500)), ("email", "not-an-email"))!;

        Assert.Equal(200, profile.DisplayName.Length);
        Assert.Null(profile.Email);
    }

    [Theory]
    [InlineData("hasgroups", "true")]
    [InlineData("_claim_names", """{"groups":"src1"}""")]
    public void Group_overage_marks_groups_incomplete(string type, string value) =>
        Assert.False(Profile("u1", false, (type, value))!.GroupsComplete);

    [Fact]
    public void Service_principals_are_services() => Assert.Equal(PersonKind.Service, Profile("app-1", service: true)!.Kind);

    [Fact]
    public void No_or_overlong_subject_means_no_profile()
    {
        Assert.Null(Profile(null));
        Assert.Null(Profile(""));
        Assert.Null(Profile(new string('s', 256)));
    }
}

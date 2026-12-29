using System.Security.Claims;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.People.Tests;

internal sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

internal sealed class FakeCaller : ICurrentCaller, ICurrentPerson
{
    public Caller Caller { get; set; } = Caller.Anonymous;

    public CurrentPerson? Person { get; set; }

    ValueTask<Caller> ICurrentCaller.GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Caller);

    ValueTask<CurrentPerson?> ICurrentPerson.GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Person);
}

internal sealed class FakePrivilegedGroups : IPrivilegedGroups
{
    public HashSet<Guid> Ids { get; } = [];

    public Task<bool> HoldsPrivilegedRoleAsync(Guid groupId, CancellationToken cancellationToken) => Task.FromResult(Ids.Contains(groupId));
}

internal static class Tokens
{
    public static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

}

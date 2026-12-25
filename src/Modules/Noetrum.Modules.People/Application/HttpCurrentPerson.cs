using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Modules.People.Application;

/// <summary>Resolves the request's caller once per request.</summary>
internal sealed class HttpCurrentPerson(
    IHttpContextAccessor httpContextAccessor,
    ICurrentCaller currentCaller,
    PersonProvisioner provisioner,
    IOptionsMonitor<PeopleOptions> options,
    IOptionsMonitor<SecurityOptions> security) : ICurrentPerson
{
    private bool _resolved;
    private CurrentPerson? _person;

    public async ValueTask<CurrentPerson?> GetAsync(CancellationToken cancellationToken)
    {
        if (_resolved)
        {
            return _person;
        }

        var user = httpContextAccessor.HttpContext?.User;
        var caller = await currentCaller.GetAsync(cancellationToken);
        var profile = user is null ? null : SignInProfile.From(user, caller, options.CurrentValue, security.CurrentValue);

        _person = profile is null ? null : await provisioner.EnsureAsync(profile, cancellationToken);
        _resolved = true;
        return _person;
    }
}

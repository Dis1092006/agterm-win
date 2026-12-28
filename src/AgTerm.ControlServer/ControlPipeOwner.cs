using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgTerm.ControlServer;

/// <summary>Who may own the control pipe agtermctl talks to. The server creates it with
/// <c>CurrentUserOnly</c>, which makes the token's default owner the pipe's owner: the user in a normal
/// process, Administrators in an elevated one. Any other owner means another account took the name.</summary>
[SupportedOSPlatform("windows")]
internal static class ControlPipeOwner
{
    public static SecurityIdentifier? Read(PipeStream pipe) =>
        pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;

    public static bool IsTrustedForCurrentToken(SecurityIdentifier? owner)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return IsTrusted(owner, identity.User, identity.Owner);
    }

    public static bool IsTrusted(SecurityIdentifier? owner, SecurityIdentifier? user, SecurityIdentifier? tokenOwner) =>
        owner is not null && (owner == user || owner == tokenOwner);
}

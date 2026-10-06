using System.Security.Claims;
using EsyaTicketing.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EsyaTicketing.Services;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    /// <summary>True when there is no HTTP request (seeding, background jobs).</summary>
    bool IsSystemContext { get; }
    int? UserId { get; }
    string Name { get; }
    bool IsClientSide { get; }
    bool IsEsyasoft { get; }
    int? ClientId { get; }
    bool HasVaptAccess { get; }
    bool IsInRole(string role);
    string? Ip { get; }
}

public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? P => accessor.HttpContext?.User;

    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true;
    public bool IsSystemContext => accessor.HttpContext is null;
    public int? UserId => int.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string Name => P?.FindFirstValue(AppClaims.FullName) ?? "";
    public bool IsClientSide => P?.FindFirstValue(AppClaims.UserType) == nameof(UserType.Client);
    public bool IsEsyasoft => P?.FindFirstValue(AppClaims.UserType) == nameof(UserType.Esyasoft);
    public int? ClientId => int.TryParse(P?.FindFirstValue(AppClaims.ClientId), out var id) ? id : null;
    public bool HasVaptAccess => P?.FindFirstValue(AppClaims.Vapt) == "1";
    public bool IsInRole(string role) => P?.IsInRole(role) == true;
    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Adds tenant / user-type claims to the auth cookie so every request knows its scope.</summary>
public class AppClaimsFactory(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole<int>> roles,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<int>>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var id = await base.GenerateClaimsAsync(user);
        id.AddClaim(new Claim(AppClaims.FullName, user.FullName));
        id.AddClaim(new Claim(AppClaims.UserType, user.UserType.ToString()));
        if (user.ClientId is int c) id.AddClaim(new Claim(AppClaims.ClientId, c.ToString()));
        if (user.CanAccessVapt) id.AddClaim(new Claim(AppClaims.Vapt, "1"));
        if (user.MustChangePassword) id.AddClaim(new Claim(AppClaims.MustChangePassword, "1"));
        return id;
    }
}

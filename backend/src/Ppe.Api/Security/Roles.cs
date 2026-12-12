using Microsoft.AspNetCore.Authorization;

namespace Ppe.Api.Security;

public static class Roles
{
    public const string SuperAdmin = "Super_Admin";
    public const string Administrator = "Administrator";
    public const string Supervisor = "Supervisor";
    public const string Reviewer = "Reviewer";
    public const string Viewer = "Viewer";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string> { SuperAdmin, Administrator, Supervisor, Reviewer, Viewer };
}

/// <summary>
/// VAPT F-10 / F-11: every endpoint carries an explicit policy, and the fallback
/// policy is "View" (authenticated AND a known role), never just "authenticated".
/// </summary>
public static class Policies
{
    public const string View = "View";
    public const string Review = "Review";
    public const string Manage = "Manage";
    public const string SuperAdmin = "SuperAdmin";

    public static void Configure(AuthorizationOptions o)
    {
        var view = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireRole(Roles.SuperAdmin, Roles.Administrator, Roles.Supervisor, Roles.Reviewer, Roles.Viewer)
            .Build();
        o.FallbackPolicy = view;
        o.AddPolicy(View, view);
        o.AddPolicy(Review, p => p.RequireAuthenticatedUser()
            .RequireRole(Roles.SuperAdmin, Roles.Administrator, Roles.Supervisor, Roles.Reviewer));
        o.AddPolicy(Manage, p => p.RequireAuthenticatedUser()
            .RequireRole(Roles.SuperAdmin, Roles.Administrator, Roles.Supervisor));
        o.AddPolicy(SuperAdmin, p => p.RequireAuthenticatedUser().RequireRole(Roles.SuperAdmin));
    }
}

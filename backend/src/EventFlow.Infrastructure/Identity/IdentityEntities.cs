using EventFlow.Domain.Common;
using Microsoft.AspNetCore.Identity;

namespace EventFlow.Infrastructure.Identity;

// ASP.NET Core Identity types live in Infrastructure so the Domain project stays free of package references.
// Domain entities refer to users and roles by id only.

/// <summary>Table <c>users</c> (profile M).</summary>
public class ApplicationUser : IdentityUser<Guid>, IHasTimestamps, IHasAuthors, IHasConcurrencyToken
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
        LockoutEnabled = true; // also for users created outside UserManager (e.g. seeders)
    }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }

    public uint RowVersion { get; set; }
}

/// <summary>Table <c>roles</c> (profile M).</summary>
public class ApplicationRole : IdentityRole<Guid>, IHasTimestamps, IHasAuthors, IHasConcurrencyToken
{
    public ApplicationRole()
    {
        Id = Guid.CreateVersion7();
    }

    public string? Description { get; set; }

    public bool IsSystem { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }

    public uint RowVersion { get; set; }
}

/// <summary>Table <c>user_roles</c> (profile T).</summary>
public class ApplicationUserRole : IdentityUserRole<Guid>, IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table <c>user_claims</c> (profile T, integer identity key fixed by Identity).</summary>
public class ApplicationUserClaim : IdentityUserClaim<Guid>, IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table <c>user_logins</c> (profile T).</summary>
public class ApplicationUserLogin : IdentityUserLogin<Guid>, IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table <c>user_tokens</c> (profile T).</summary>
public class ApplicationUserToken : IdentityUserToken<Guid>, IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Table <c>role_claims</c> (profile T, integer identity key fixed by Identity).</summary>
public class ApplicationRoleClaim : IdentityRoleClaim<Guid>, IHasTimestamps
{
    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

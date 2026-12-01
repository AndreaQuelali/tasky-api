using Microsoft.AspNetCore.Identity;

namespace Tasky.Infrastructure.Auth;

/// <summary>Usuario de Identity. Vive en Infrastructure para que Domain no dependa de Identity.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
    }

    public string FullName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}

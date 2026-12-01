using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Tasky.Domain.Auth;
using Tasky.Infrastructure.Auth;

namespace Tasky.Infrastructure.Persistence;

public sealed class TaskyDbContext(DbContextOptions<TaskyDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Carga todas las IEntityTypeConfiguration<T> de este ensamblado.
        builder.ApplyConfigurationsFromAssembly(typeof(TaskyDbContext).Assembly);
    }
}

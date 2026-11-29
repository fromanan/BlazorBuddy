using Application.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Data;

public class RootContext : DbContext
{
    public RootContext(DbContextOptions<RootContext> options) : base(options) { }

    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Window> Windows => Set<Window>();
    public DbSet<Tab> Tabs => Set<Tab>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Session>().HasIndex(session => session.SourceKey).IsUnique();
        modelBuilder.Entity<Session>().HasIndex(session => session.RestoreKey).IsUnique();
        modelBuilder.Entity<Session>().HasMany(session => session.Windows)
            .WithOne().HasForeignKey(window => window.SessionId);
        modelBuilder.Entity<Window>().HasMany(window => window.Tabs)
            .WithOne().HasForeignKey(tab => tab.WindowId);
    }
}

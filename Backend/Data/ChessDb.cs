using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ChessMaster.Data;

public sealed class ChessDb(DbContextOptions<ChessDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Rating> Ratings => Set<Rating>();
    public DbSet<Game> Games => Set<Game>();
    public DbSet<LiveGame> LiveGames => Set<LiveGame>();
    public DbSet<Friendship> Friendships => Set<Friendship>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Ignore(u => u.PlayerId);
            e.Property(u => u.Username).HasMaxLength(20);
            e.Property(u => u.NormalizedName).HasMaxLength(20);
            e.HasIndex(u => u.NormalizedName).IsUnique();
            e.Property(u => u.Avatar).HasMaxLength(16);
            // Eine gleichzeitig laufende Anmeldung mit dem alten Passwort oder Token scheitert dadurch beim Speichern.
            e.Property(u => u.TokenVersion).IsConcurrencyToken();
        });
        b.Entity<Rating>(e =>
        {
            e.HasKey(r => new { r.UserId, r.Category });
            e.Property(r => r.Category).HasMaxLength(16);
            e.HasIndex(r => new { r.Category, r.Value }).IsDescending(false, true);
            e.HasOne(r => r.User).WithMany(u => u.Ratings).HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Game>(e =>
        {
            e.Property(g => g.Id).HasMaxLength(32);
            e.Property(g => g.WhiteId).HasMaxLength(40); e.Property(g => g.BlackId).HasMaxLength(40);
            e.Property(g => g.WhiteName).HasMaxLength(20); e.Property(g => g.BlackName).HasMaxLength(20);
            e.Property(g => g.Category).HasMaxLength(16); e.Property(g => g.Result).HasMaxLength(8); e.Property(g => g.Reason).HasMaxLength(24);
            e.HasIndex(g => new { g.WhiteId, g.EndedAt }); e.HasIndex(g => new { g.BlackId, g.EndedAt });
            e.HasIndex(g => g.EndedAt);
        });
        b.Entity<LiveGame>(e => { e.Property(g => g.Id).HasMaxLength(32); e.Property(g => g.State).HasColumnType("jsonb"); });
        b.Entity<Friendship>(e =>
        {
            e.HasKey(f => new { f.RequesterId, f.AddresseeId });
            e.HasIndex(f => f.AddresseeId);
            e.HasOne(f => f.Requester).WithMany().HasForeignKey(f => f.RequesterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.Addressee).WithMany().HasForeignKey(f => f.AddresseeId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Nur fuer "dotnet ef migrations add"; verbindet sich nicht.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ChessDb>
{
    public ChessDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<ChessDb>().UseNpgsql("Host=localhost;Database=design").Options);
}

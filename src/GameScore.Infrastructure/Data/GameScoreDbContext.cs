using GameScore.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace GameScore.Infrastructure.Data;

public class GameScoreDbContext : DbContext
{
    public DbSet<GameList> GameLists => Set<GameList>();
    public DbSet<GameEntry> GameEntries => Set<GameEntry>();

    public GameScoreDbContext(DbContextOptions<GameScoreDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GameList>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(120);
            entity.Property(x => x.Description).HasMaxLength(500);
            entity.HasMany(x => x.Games)
                  .WithOne(x => x.List)
                  .HasForeignKey(x => x.ListId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GameEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).IsRequired().HasMaxLength(250);
            entity.Property(x => x.EnglishTitle).HasMaxLength(250);
            entity.Property(x => x.PlayedVersionTitle).HasMaxLength(250);
            entity.Property(x => x.ScoreLabel).HasMaxLength(50);
            entity.Property(x => x.PlayedPlatforms).HasMaxLength(120);
            entity.Property(x => x.OriginalTitle).HasMaxLength(250);
            entity.Property(x => x.OriginalPlatforms).HasMaxLength(120);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.Property(x => x.ShortReview).HasMaxLength(1000);
            entity.Property(x => x.ExternalSource).HasMaxLength(50);
            entity.Property(x => x.ExternalId).HasMaxLength(100);

            entity.Ignore(x => x.DisplayTitleWithYear);
            entity.Ignore(x => x.DisplayScore);
            entity.Ignore(x => x.OriginSummary);
            entity.Ignore(x => x.CombinedNotes);

            entity.HasIndex(x => x.ListId);
            entity.HasIndex(x => x.Title);
            entity.HasIndex(x => x.EnglishTitle);
        });
    }
}

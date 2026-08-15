using FileSync.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Data;

/// <summary>
/// The development web database for published NAS file inventory.
/// </summary>
public sealed class FileSyncDbContext : DbContext
{
    public FileSyncDbContext(DbContextOptions<FileSyncDbContext> options)
        : base(options)
    {
    }

    public DbSet<StorageNodeEntity> StorageNodes => Set<StorageNodeEntity>();

    public DbSet<FileEntryEntity> FileEntries => Set<FileEntryEntity>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StorageNodeEntity>(entity =>
        {
            entity.ToTable("StorageNodes");
            entity.HasKey(storageNode => storageNode.StorageNodeId);
            entity.Property(storageNode => storageNode.StorageNodeId).HasMaxLength(200);
        });

        modelBuilder.Entity<FileEntryEntity>(entity =>
        {
            entity.ToTable("Files");
            entity.HasKey(fileEntry => fileEntry.Id);
            entity.Property(fileEntry => fileEntry.RelativePath).HasMaxLength(2000);
            entity.Property(fileEntry => fileEntry.Name).HasMaxLength(500);
            entity.HasIndex(fileEntry => new { fileEntry.StorageNodeId, fileEntry.RelativePath }).IsUnique();
            entity.HasOne(fileEntry => fileEntry.StorageNode)
                .WithMany(storageNode => storageNode.FileEntries)
                .HasForeignKey(fileEntry => fileEntry.StorageNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

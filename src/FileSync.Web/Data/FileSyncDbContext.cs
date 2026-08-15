using FileSync.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Data;

/// <summary>
/// The development web database for published NAS inventory and download requests.
/// </summary>
public sealed class FileSyncDbContext : DbContext
{
    public FileSyncDbContext(DbContextOptions<FileSyncDbContext> options)
        : base(options)
    {
    }

    public DbSet<StorageNodeEntity> StorageNodes => Set<StorageNodeEntity>();

    public DbSet<FileEntryEntity> FileEntries => Set<FileEntryEntity>();

    public DbSet<FileRequestEntity> FileRequests => Set<FileRequestEntity>();

    public DbSet<InventoryScanEntity> InventoryScans => Set<InventoryScanEntity>();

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
            entity.Property(fileEntry => fileEntry.ParentRelativePath).HasMaxLength(2000);
            entity.Property(fileEntry => fileEntry.Name).HasMaxLength(500);
            entity.Property(fileEntry => fileEntry.NameSortKey).HasMaxLength(2000);
            entity.Property(fileEntry => fileEntry.NameSortKeyVersion).HasDefaultValue(1);
            entity.HasIndex(fileEntry => new { fileEntry.StorageNodeId, fileEntry.RelativePath }).IsUnique();
            entity.HasIndex(fileEntry => new
                {
                    fileEntry.StorageNodeId,
                    fileEntry.Exists,
                    fileEntry.ParentRelativePath,
                    fileEntry.IsDirectory,
                    fileEntry.NameSortKey,
                    fileEntry.RelativePath
                })
                .IsDescending(false, false, false, true, false, false)
                .HasDatabaseName("IX_Files_Browse");
            entity.HasOne(fileEntry => fileEntry.StorageNode)
                .WithMany(storageNode => storageNode.FileEntries)
                .HasForeignKey(fileEntry => fileEntry.StorageNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FileRequestEntity>(entity =>
        {
            entity.ToTable("FileRequests");
            entity.HasKey(fileRequest => fileRequest.RequestId);
            entity.Property(fileRequest => fileRequest.RequestId).HasMaxLength(64);
            entity.Property(fileRequest => fileRequest.RelativePath).HasMaxLength(2000);
            entity.Property(fileRequest => fileRequest.FileName).HasMaxLength(500);
            entity.Property(fileRequest => fileRequest.ConnectorJobId).HasMaxLength(64);
            entity.Property(fileRequest => fileRequest.ObjectKey).HasMaxLength(2500);
            entity.Property(fileRequest => fileRequest.DeliveryUrl).HasMaxLength(4000);
            entity.Property(fileRequest => fileRequest.SourceSizeBytes);
            entity.Property(fileRequest => fileRequest.FailureMessage).HasMaxLength(2000);
            entity.Property(fileRequest => fileRequest.Status).HasConversion<string>().HasMaxLength(50);
            entity.HasIndex(fileRequest => new { fileRequest.StorageNodeId, fileRequest.RequestedUtc });
            entity.HasIndex(fileRequest => new
                {
                    fileRequest.StorageNodeId,
                    fileRequest.RelativePath,
                    fileRequest.Status,
                    fileRequest.ObjectKey,
                    fileRequest.SourceSizeBytes,
                    fileRequest.SourceLastModifiedUtc
                })
                .HasDatabaseName("IX_FileRequests_CacheLookup");
            entity.HasOne(fileRequest => fileRequest.StorageNode)
                .WithMany(storageNode => storageNode.FileRequests)
                .HasForeignKey(fileRequest => fileRequest.StorageNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InventoryScanEntity>(entity =>
        {
            entity.ToTable("InventoryScans");
            entity.HasKey(scan => scan.ScanId);
            entity.Property(scan => scan.State).HasConversion<string>().HasMaxLength(50);
            entity.HasIndex(scan => new { scan.StorageNodeId, scan.State });
            entity.HasOne(scan => scan.StorageNode)
                .WithMany(storageNode => storageNode.InventoryScans)
                .HasForeignKey(scan => scan.StorageNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

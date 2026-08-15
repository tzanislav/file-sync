using System;
using FileSync.Web.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileSync.Web.Migrations;

/// <inheritdoc />
[DbContext(typeof(FileSyncDbContext))]
[Migration("20260815113000_InitialCreate")]
public partial class InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StorageNodes",
            columns: table => new
            {
                StorageNodeId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                LastInventoryScanUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_StorageNodes", x => x.StorageNodeId));

        migrationBuilder.CreateTable(
            name: "Files",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false).Annotation("Sqlite:Autoincrement", true),
                StorageNodeId = table.Column<string>(type: "TEXT", nullable: false),
                RelativePath = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                ParentRelativePath = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                NameSortKey = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                IsDirectory = table.Column<bool>(type: "INTEGER", nullable: false),
                SizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                LastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastScannedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastSeenScanId = table.Column<long>(type: "INTEGER", nullable: true),
                Exists = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Files", x => x.Id);
                table.ForeignKey(
                    name: "FK_Files_StorageNodes_StorageNodeId",
                    column: x => x.StorageNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "StorageNodeId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FileRequests",
            columns: table => new
            {
                RequestId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                StorageNodeId = table.Column<string>(type: "TEXT", nullable: false),
                RelativePath = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                FileName = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                RequestedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                AcceptedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                QueuedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                UploadStartedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                CompletedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                BytesTransferred = table.Column<long>(type: "INTEGER", nullable: true),
                TotalBytes = table.Column<long>(type: "INTEGER", nullable: true),
                ConnectorJobId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                ObjectKey = table.Column<string>(type: "TEXT", maxLength: 2500, nullable: true),
                DeliveryUrl = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                SourceSizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                SourceLastModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                FailureMessage = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FileRequests", x => x.RequestId);
                table.ForeignKey(
                    name: "FK_FileRequests_StorageNodes_StorageNodeId",
                    column: x => x.StorageNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "StorageNodeId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FileRequests_CacheLookup",
            table: "FileRequests",
            columns: new[] { "StorageNodeId", "RelativePath", "Status", "ObjectKey", "SourceSizeBytes", "SourceLastModifiedUtc" });
        migrationBuilder.CreateIndex(
            name: "IX_FileRequests_StorageNodeId_RequestedUtc",
            table: "FileRequests",
            columns: new[] { "StorageNodeId", "RequestedUtc" });
        migrationBuilder.CreateIndex(
            name: "IX_Files_Browse",
            table: "Files",
            columns: new[] { "StorageNodeId", "Exists", "ParentRelativePath", "IsDirectory", "NameSortKey", "RelativePath" },
            descending: new[] { false, false, false, true, false, false });
        migrationBuilder.CreateIndex(
            name: "IX_Files_StorageNodeId_RelativePath",
            table: "Files",
            columns: new[] { "StorageNodeId", "RelativePath" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FileRequests");
        migrationBuilder.DropTable(name: "Files");
        migrationBuilder.DropTable(name: "StorageNodes");
    }
}

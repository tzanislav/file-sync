using System;
using FileSync.Web.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileSync.Web.Migrations;

/// <inheritdoc />
[DbContext(typeof(FileSyncDbContext))]
[Migration("20260815123000_AddInventoryScanSessions")]
public partial class AddInventoryScanSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "InventoryScans",
            columns: table => new
            {
                ScanId = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                StorageNodeId = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                StartedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastUpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                CompletedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastAppliedBatchNumber = table.Column<int>(type: "INTEGER", nullable: false),
                PublishedEntryCount = table.Column<int>(type: "INTEGER", nullable: false),
                MarkedDeletedEntryCount = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryScans", x => x.ScanId);
                table.ForeignKey(
                    name: "FK_InventoryScans_StorageNodes_StorageNodeId",
                    column: x => x.StorageNodeId,
                    principalTable: "StorageNodes",
                    principalColumn: "StorageNodeId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_InventoryScans_StorageNodeId_State",
            table: "InventoryScans",
            columns: new[] { "StorageNodeId", "State" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "InventoryScans");
    }
}

using FileSync.Web.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileSync.Web.Migrations;

/// <inheritdoc />
[DbContext(typeof(FileSyncDbContext))]
[Migration("20260815150000_AddNaturalNameSortKeyVersion")]
public partial class AddNaturalNameSortKeyVersion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "NameSortKeyVersion",
            table: "Files",
            type: "INTEGER",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.CreateIndex(
            name: "IX_Files_NameSortKeyVersion_Id",
            table: "Files",
            columns: new[] { "NameSortKeyVersion", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Files_NameSortKeyVersion_Id",
            table: "Files");

        migrationBuilder.DropColumn(
            name: "NameSortKeyVersion",
            table: "Files");
    }
}

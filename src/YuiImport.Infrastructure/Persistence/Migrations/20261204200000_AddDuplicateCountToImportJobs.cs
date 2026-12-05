using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YuiImport.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDuplicateCountToImportJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "duplicate_count",
                table: "import_jobs",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "duplicate_count",
                table: "import_jobs");
        }
    }
}

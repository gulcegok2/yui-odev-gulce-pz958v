using Microsoft.EntityFrameworkCore.Migrations;
using YuiImport.Infrastructure.Persistence;

#nullable disable

namespace YuiImport.Infrastructure.Persistence.Migrations;

public partial class AddImportJobOwner : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "owner_id", table: "import_jobs", type: "character varying(128)", maxLength: 128, nullable: true);
        migrationBuilder.CreateIndex(name: "ix_import_jobs_owner_created_at", table: "import_jobs", columns: new[] { "owner_id", "created_at" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "ix_import_jobs_owner_created_at", table: "import_jobs");
        migrationBuilder.DropColumn(name: "owner_id", table: "import_jobs");
    }
}

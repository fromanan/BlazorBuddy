using Application.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Application.Migrations;

[DbContext(typeof(RootContext))]
[Migration("20261129193000_HistoryAndCollectionOrganization")]
public class HistoryAndCollectionOrganization : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>("source_key", "Sessions", "TEXT", nullable: true);
        migration.AddColumn<string>("color", "Sessions", "TEXT", nullable: true);
        migration.AddColumn<bool>("is_pinned", "Sessions", "INTEGER", nullable: false, defaultValue: false);
        migration.CreateIndex("IX_Sessions_source_key", "Sessions", "source_key", unique: true);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropIndex("IX_Sessions_source_key", "Sessions");
        migration.DropColumn("source_key", "Sessions");
        migration.DropColumn("color", "Sessions");
        migration.DropColumn("is_pinned", "Sessions");
    }
}

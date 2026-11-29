using Application.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Application.Migrations;

[DbContext(typeof(RootContext))]
[Migration("20261129203000_SessionBuddyBackupMetadata")]
public class SessionBuddyBackupMetadata : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        foreach (var table in new[] { "Sessions", "Windows", "Tabs" })
            migration.AddColumn<string>("backup_metadata", table, "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migration)
    {
        foreach (var table in new[] { "Sessions", "Windows", "Tabs" })
            migration.DropColumn("backup_metadata", table);
    }
}

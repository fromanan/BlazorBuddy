using Application.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Application.Migrations;

[DbContext(typeof(RootContext))]
[Migration("20261129203100_BackupRestoreIdentity")]
public class BackupRestoreIdentity : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>("restore_key", "Sessions", "TEXT", nullable: true);
        migration.CreateIndex("IX_Sessions_restore_key", "Sessions", "restore_key", unique: true);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropIndex("IX_Sessions_restore_key", "Sessions");
        migration.DropColumn("restore_key", "Sessions");
    }
}

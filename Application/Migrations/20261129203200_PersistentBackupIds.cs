using Application.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Application.Migrations;

[DbContext(typeof(RootContext))]
[Migration("20261129203200_PersistentBackupIds")]
public class PersistentBackupIds : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<string>("backup_id", "Sessions", "TEXT", nullable: false, defaultValue: "");
        migration.Sql("UPDATE Sessions SET backup_id = lower(hex(randomblob(16)))");
    }

    protected override void Down(MigrationBuilder migration) => migration.DropColumn("backup_id", "Sessions");
}

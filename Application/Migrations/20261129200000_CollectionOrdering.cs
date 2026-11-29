using Application.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Application.Migrations;

[DbContext(typeof(RootContext))]
[Migration("20261129200000_CollectionOrdering")]
public class CollectionOrdering : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<int>("sort_position", "Windows", "INTEGER", nullable: false, defaultValue: 0);
        migration.AddColumn<int>("sort_position", "Tabs", "INTEGER", nullable: false, defaultValue: 0);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropColumn("sort_position", "Windows");
        migration.DropColumn("sort_position", "Tabs");
    }
}

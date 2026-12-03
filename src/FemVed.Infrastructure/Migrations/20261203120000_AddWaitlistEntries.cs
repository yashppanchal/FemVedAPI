using FemVed.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FemVed.Infrastructure.Migrations;

/// <inheritdoc />
/// <remarks>
/// Adds the <c>waitlist_entries</c> table that stores emails captured by the public
/// "Join the waitlist" form on the home page (<c>POST /api/v1/waitlist</c>).
/// Uses <c>IF NOT EXISTS</c> so it is safe if the table was created manually from
/// <c>database/femved_schema.sql</c> first.
/// </remarks>
[DbContext(typeof(AppDbContext))]
[Migration("20261203120000_AddWaitlistEntries")]
public partial class AddWaitlistEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
CREATE TABLE IF NOT EXISTS waitlist_entries (
    id            UUID         NOT NULL DEFAULT gen_random_uuid(),
    email         VARCHAR(254) NOT NULL,
    source        VARCHAR(50)  NULL,
    country_code  VARCHAR(5)   NULL,
    created_at    TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    CONSTRAINT pk_waitlist_entries PRIMARY KEY (id)
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_waitlist_entries_email ON waitlist_entries (email);
CREATE INDEX IF NOT EXISTS idx_waitlist_entries_created_at ON waitlist_entries (created_at);
");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS waitlist_entries;");
    }
}

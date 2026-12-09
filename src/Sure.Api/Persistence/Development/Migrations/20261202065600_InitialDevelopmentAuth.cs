using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sure.Api.Persistence.Development.Migrations
{
    /// <inheritdoc />
    public partial class InitialDevelopmentAuth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sure_dev");

            migrationBuilder.CreateTable(
                name: "otp_challenges",
                schema: "sure_dev",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    phone_e164 = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    browser_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    code_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    code_salt = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resend_available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    privacy_notice_shown_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    privacy_notice_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    wrong_attempts = table.Column<int>(type: "integer", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    continuation_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    continuation_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_otp_challenges", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rate_states",
                schema: "sure_dev",
                columns: table => new
                {
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    window_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rate_states", x => x.key_hash);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "sure_dev",
                columns: table => new
                {
                    id_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessions", x => x.id_hash);
                });

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_continuation_hash",
                schema: "sure_dev",
                table: "otp_challenges",
                column: "continuation_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_phone_e164_created_at",
                schema: "sure_dev",
                table: "otp_challenges",
                columns: new[] { "phone_e164", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_sessions_member_id",
                schema: "sure_dev",
                table: "sessions",
                column: "member_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "otp_challenges",
                schema: "sure_dev");

            migrationBuilder.DropTable(
                name: "rate_states",
                schema: "sure_dev");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "sure_dev");
        }
    }
}

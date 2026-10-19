using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase3Reports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.AddColumn<decimal>(
                name: "accumulated_sales",
                table: "terminals",
                type: "numeric(16,2)",
                precision: 16,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<long>(
                name: "refund_counter",
                table: "terminals",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "reset_counter",
                table: "terminals",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "z_counter",
                table: "terminals",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "discount_id_type",
                table: "sales",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_rate",
                table: "sales",
                type: "numeric(5,4)",
                precision: 5,
                scale: 4,
                nullable: false,
                defaultValue: 0.12m);

            migrationBuilder.AddColumn<decimal>(
                name: "unit_cost",
                table: "sale_lines",
                type: "numeric(14,4)",
                precision: 14,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            // Existing sales were priced at the default 12% VAT (the column default above), and their lines get the
            // product's current cost as the best available cost snapshot.
            migrationBuilder.Sql("""
                UPDATE sale_lines l
                SET unit_cost = p.cost_price
                FROM products p
                WHERE p.id = l.product_id;
                """);

            // New permission keys for databases seeded before Phase 3 (fresh databases are seeded on startup).
            migrationBuilder.Sql("""
                INSERT INTO role_permissions (id, role, key, mode)
                SELECT gen_random_uuid(), r.role, k.key, CASE WHEN r.role = 'Cashier' THEN 'Pin' ELSE 'Allowed' END
                FROM (VALUES ('Owner'), ('Manager'), ('Cashier')) AS r(role)
                CROSS JOIN (VALUES ('PaidOut'), ('EndOfDay')) AS k(key)
                WHERE EXISTS (SELECT 1 FROM role_permissions)
                ON CONFLICT (role, key) DO NOTHING;
                """);

            migrationBuilder.CreateTable(
                name: "paid_outs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    terminal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    cashier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_paid_outs", x => x.id);
                    table.ForeignKey(
                        name: "fk_paid_outs_approval_events_approval_event_id",
                        column: x => x.approval_event_id,
                        principalTable: "approval_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paid_outs_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paid_outs_terminals_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paid_outs_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_paid_outs_users_cashier_id",
                        column: x => x.cashier_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refunds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    terminal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cashier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    return_to_stock = table.Column<bool>(type: "boolean", nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reference_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vatable_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat_exempt_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    zero_rated_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    less_vat = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    reprint_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_refunds", x => x.id);
                    table.ForeignKey(
                        name: "fk_refunds_approval_events_approval_event_id",
                        column: x => x.approval_event_id,
                        principalTable: "approval_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refunds_sales_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refunds_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refunds_terminals_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refunds_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refunds_users_cashier_id",
                        column: x => x.cashier_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "z_readings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    terminal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    z_counter = table.Column<int>(type: "integer", nullable: false),
                    reset_counter = table.Column<int>(type: "integer", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    report_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    start_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    end_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    begin_si_no = table.Column<long>(type: "bigint", nullable: true),
                    end_si_no = table.Column<long>(type: "bigint", nullable: true),
                    begin_return_no = table.Column<long>(type: "bigint", nullable: true),
                    end_return_no = table.Column<long>(type: "bigint", nullable: true),
                    transaction_count = table.Column<int>(type: "integer", nullable: false),
                    return_count = table.Column<int>(type: "integer", nullable: false),
                    shift_count = table.Column<int>(type: "integer", nullable: false),
                    previous_accumulated_sales = table.Column<decimal>(type: "numeric(16,2)", precision: 16, scale: 2, nullable: false),
                    sales_for_the_day = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    present_accumulated_sales = table.Column<decimal>(type: "numeric(16,2)", precision: 16, scale: 2, nullable: false),
                    vatable_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat_exempt_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    zero_rated_sales = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    gross_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    less_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    less_return = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    less_vat_adjustment = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    net_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    senior_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    pwd_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    sc_pwd_unspecified_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    other_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    senior_count = table.Column<int>(type: "integer", nullable: false),
                    pwd_count = table.Column<int>(type: "integer", nullable: false),
                    senior_vat_exemption = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    pwd_vat_exemption = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    sc_pwd_unspecified_vat_exemption = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    vat_on_returns = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    voided_line_count = table.Column<int>(type: "integer", nullable: false),
                    voided_line_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    opening_fund = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    paid_outs = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    cash_in_drawer = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    short_over = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reprint_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    header_store_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    header_operator_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    header_address = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    header_vat_reg_tin = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    header_machine_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    header_serial_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    header_ptu_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    header_pos_provider_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    header_accreditation_no = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    header_receipt_footer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_z_readings", x => x.id);
                    table.ForeignKey(
                        name: "fk_z_readings_approval_events_approval_event_id",
                        column: x => x.approval_event_id,
                        principalTable: "approval_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_z_readings_terminals_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_z_readings_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_z_readings_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "refund_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    refund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    sale_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name_snapshot = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    qty = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    tier_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(14,4)", precision: 14, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_refund_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_refund_lines_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_refund_lines_refunds_refund_id",
                        column: x => x.refund_id,
                        principalTable: "refunds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_refund_lines_sale_lines_sale_line_id",
                        column: x => x.sale_line_id,
                        principalTable: "sale_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "z_reading_methods",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    z_reading_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    count = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_z_reading_methods", x => x.id);
                    table.ForeignKey(
                        name: "fk_z_reading_methods_z_readings_z_reading_id",
                        column: x => x.z_reading_id,
                        principalTable: "z_readings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_products_name_trgm",
                table: "products",
                column: "name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_paid_outs_approval_event_id",
                table: "paid_outs",
                column: "approval_event_id");

            migrationBuilder.CreateIndex(
                name: "ix_paid_outs_approved_by_id",
                table: "paid_outs",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_paid_outs_cashier_id",
                table: "paid_outs",
                column: "cashier_id");

            migrationBuilder.CreateIndex(
                name: "ix_paid_outs_shift_id",
                table: "paid_outs",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_paid_outs_terminal_id_created_at",
                table: "paid_outs",
                columns: new[] { "terminal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_refund_lines_product_id",
                table: "refund_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_refund_lines_refund_id",
                table: "refund_lines",
                column: "refund_id");

            migrationBuilder.CreateIndex(
                name: "ix_refund_lines_sale_line_id",
                table: "refund_lines",
                column: "sale_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_approval_event_id",
                table: "refunds",
                column: "approval_event_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_approved_by_id",
                table: "refunds",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_cashier_id",
                table: "refunds",
                column: "cashier_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_created_at",
                table: "refunds",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_sale_id",
                table: "refunds",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_shift_id",
                table: "refunds",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_refunds_terminal_id_number",
                table: "refunds",
                columns: new[] { "terminal_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_z_reading_methods_z_reading_id_kind_method",
                table: "z_reading_methods",
                columns: new[] { "z_reading_id", "kind", "method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_z_readings_approval_event_id",
                table: "z_readings",
                column: "approval_event_id");

            migrationBuilder.CreateIndex(
                name: "ix_z_readings_approved_by_id",
                table: "z_readings",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_z_readings_created_by_id",
                table: "z_readings",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_z_readings_report_at",
                table: "z_readings",
                column: "report_at");

            migrationBuilder.CreateIndex(
                name: "ix_z_readings_terminal_id_z_counter",
                table: "z_readings",
                columns: new[] { "terminal_id", "z_counter" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "paid_outs");

            migrationBuilder.DropTable(
                name: "refund_lines");

            migrationBuilder.DropTable(
                name: "z_reading_methods");

            migrationBuilder.DropTable(
                name: "refunds");

            migrationBuilder.DropTable(
                name: "z_readings");

            migrationBuilder.DropIndex(
                name: "ix_products_name_trgm",
                table: "products");

            migrationBuilder.DropColumn(
                name: "accumulated_sales",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "refund_counter",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "reset_counter",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "z_counter",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "discount_id_type",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "vat_rate",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "unit_cost",
                table: "sale_lines");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}

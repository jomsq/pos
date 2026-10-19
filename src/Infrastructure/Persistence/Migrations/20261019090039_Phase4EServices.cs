using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase4EServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "billers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    account_label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_billers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "eservice_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cash_in_out_fee_per500 = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    load_margin = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                    g_cash_low_threshold = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    load_low_threshold = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    bills_low_threshold = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    store_g_cash_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eservice_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "load_promos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    validity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    network = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_load_promos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "wallets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    balance = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_wallets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "eservice_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    shift_id = table.Column<Guid>(type: "uuid", nullable: false),
                    terminal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cashier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    margin = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    collect = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    give = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    drawer_delta = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    wallet = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    wallet_delta = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    wallet_balance_after = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    customer_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    fee_mode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    network = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    load_promo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_label = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    biller_id = table.Column<Guid>(type: "uuid", nullable: true),
                    biller_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    account_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    account_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    reference_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eservice_transactions", x => x.id);
                    table.ForeignKey(
                        name: "fk_eservice_transactions_billers_biller_id",
                        column: x => x.biller_id,
                        principalTable: "billers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eservice_transactions_load_promos_load_promo_id",
                        column: x => x.load_promo_id,
                        principalTable: "load_promos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eservice_transactions_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eservice_transactions_terminals_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eservice_transactions_users_cashier_id",
                        column: x => x.cashier_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "wallet_movements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    delta = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    balance_after = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ref_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    e_service_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_wallet_movements", x => x.id);
                    table.ForeignKey(
                        name: "fk_wallet_movements_approval_events_approval_event_id",
                        column: x => x.approval_event_id,
                        principalTable: "approval_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wallet_movements_eservice_transactions_e_service_transactio",
                        column: x => x.e_service_transaction_id,
                        principalTable: "eservice_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wallet_movements_users_approved_by_id",
                        column: x => x.approved_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wallet_movements_users_by_id",
                        column: x => x.by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_wallet_movements_wallets_wallet_id",
                        column: x => x.wallet_id,
                        principalTable: "wallets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_billers_name",
                table: "billers",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_biller_id",
                table: "eservice_transactions",
                column: "biller_id");

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_cashier_id",
                table: "eservice_transactions",
                column: "cashier_id");

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_created_at",
                table: "eservice_transactions",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_load_promo_id",
                table: "eservice_transactions",
                column: "load_promo_id");

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_shift_id",
                table: "eservice_transactions",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_terminal_id_created_at",
                table: "eservice_transactions",
                columns: new[] { "terminal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_eservice_transactions_type_reference_no",
                table: "eservice_transactions",
                columns: new[] { "type", "reference_no" },
                unique: true,
                filter: "reference_no IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_load_promos_label",
                table: "load_promos",
                column: "label");

            migrationBuilder.CreateIndex(
                name: "ix_wallet_movements_approval_event_id",
                table: "wallet_movements",
                column: "approval_event_id");

            migrationBuilder.CreateIndex(
                name: "ix_wallet_movements_approved_by_id",
                table: "wallet_movements",
                column: "approved_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_wallet_movements_by_id",
                table: "wallet_movements",
                column: "by_id");

            migrationBuilder.CreateIndex(
                name: "ix_wallet_movements_e_service_transaction_id",
                table: "wallet_movements",
                column: "e_service_transaction_id");

            migrationBuilder.CreateIndex(
                name: "ix_wallet_movements_wallet_id_created_at",
                table: "wallet_movements",
                columns: new[] { "wallet_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_wallets_kind",
                table: "wallets",
                column: "kind",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "eservice_settings");

            migrationBuilder.DropTable(
                name: "wallet_movements");

            migrationBuilder.DropTable(
                name: "eservice_transactions");

            migrationBuilder.DropTable(
                name: "wallets");

            migrationBuilder.DropTable(
                name: "billers");

            migrationBuilder.DropTable(
                name: "load_promos");
        }
    }
}

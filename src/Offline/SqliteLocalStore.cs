using System.Globalization;
using System.Text.Json;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;
using Contracts.Sync;
using Microsoft.Data.Sqlite;

namespace Offline;

/// <summary>
/// A <see cref="ILocalStore"/> backed by a single SQLite database file. DTOs are stored as JSON in a value column
/// (enums serialise as strings via the Contracts converters); SI/shift counters and the queue's Seq are real
/// integer columns so they can be advanced atomically with <c>UPDATE … RETURNING</c>.
/// <para>
/// One connection is held open for the store's lifetime (so a <c>:memory:</c> database survives) and all access is
/// serialised through a semaphore, because a SQLite connection is not safe for concurrent commands.
/// </para>
/// </summary>
public sealed class SqliteLocalStore : ILocalStore, IAsyncDisposable, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Opens (creating if needed) the database at <paramref name="dataSource"/> and ensures the schema. The data
    /// source is a plain file path, or an in-memory source such as
    /// <c>"file:test?mode=memory&amp;cache=shared"</c> for tests.
    /// </summary>
    public SqliteLocalStore(string dataSource)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dataSource }.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;");
        CreateSchema();
    }

    private void CreateSchema() => Execute(
        """
        CREATE TABLE IF NOT EXISTS catalog_meta (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            version INTEGER NOT NULL DEFAULT 0,
            last_sync_at TEXT,
            terminal_json TEXT
        );
        INSERT OR IGNORE INTO catalog_meta (id, version) VALUES (1, 0);

        CREATE TABLE IF NOT EXISTS products (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            sku TEXT NOT NULL,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS barcodes (
            code TEXT PRIMARY KEY,
            product_id TEXT NOT NULL,
            unit_name TEXT NOT NULL,
            qty_in_base TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS customers (
            id TEXT PRIMARY KEY,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS settings (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS permissions (
            role TEXT NOT NULL,
            key TEXT NOT NULL,
            mode TEXT NOT NULL,
            PRIMARY KEY (role, key)
        );
        CREATE TABLE IF NOT EXISTS approvers (
            user_id TEXT PRIMARY KEY,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS counters (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            next_si INTEGER NOT NULL,
            next_shift INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS op_queue (
            seq INTEGER PRIMARY KEY AUTOINCREMENT,
            client_id TEXT NOT NULL,
            kind TEXT NOT NULL,
            json TEXT NOT NULL,
            label TEXT NOT NULL,
            amount TEXT NOT NULL,
            created_at TEXT NOT NULL,
            done INTEGER NOT NULL DEFAULT 0,
            rejected INTEGER NOT NULL DEFAULT 0,
            message TEXT
        );
        CREATE TABLE IF NOT EXISTS price_changes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS session (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            cashier_id TEXT,
            cashier_name TEXT
        );
        INSERT OR IGNORE INTO session (id) VALUES (1);
        CREATE TABLE IF NOT EXISTS open_shift (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            shift_id TEXT NOT NULL,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS receipts (
            ord INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id TEXT NOT NULL UNIQUE,
            shift_id TEXT NOT NULL,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS held_sales (
            ord INTEGER PRIMARY KEY AUTOINCREMENT,
            id TEXT NOT NULL UNIQUE,
            json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS held_counter (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            shift_id TEXT NOT NULL,
            n INTEGER NOT NULL
        );
        """);

    // --- Catalog snapshot ---------------------------------------------------

    public Task SaveCatalogAsync(CatalogSnapshotDto snapshot, CancellationToken cancellationToken = default) =>
        WithTransaction(tx =>
        {
            if (snapshot.Full)
            {
                Execute("DELETE FROM products; DELETE FROM barcodes; DELETE FROM customers; DELETE FROM approvers; DELETE FROM permissions;", tx);
            }
            else
            {
                foreach (var removed in snapshot.RemovedProductIds)
                {
                    using var del = _connection.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM products WHERE id = $id; DELETE FROM barcodes WHERE product_id = $id;";
                    del.Parameters.AddWithValue("$id", removed.ToString());
                    del.ExecuteNonQuery();
                }
            }

            foreach (var product in snapshot.Products)
            {
                using var up = _connection.CreateCommand();
                up.Transaction = tx;
                up.CommandText =
                    "INSERT INTO products (id, name, sku, json) VALUES ($id, $name, $sku, $json) " +
                    "ON CONFLICT(id) DO UPDATE SET name = $name, sku = $sku, json = $json;";
                up.Parameters.AddWithValue("$id", product.Id.ToString());
                up.Parameters.AddWithValue("$name", product.Name);
                up.Parameters.AddWithValue("$sku", product.Sku);
                up.Parameters.AddWithValue("$json", JsonSerializer.Serialize(product, Json));
                up.ExecuteNonQuery();

                // Refresh this product's barcode rows so a delta keeps scan lookups in step.
                using var delBc = _connection.CreateCommand();
                delBc.Transaction = tx;
                delBc.CommandText = "DELETE FROM barcodes WHERE product_id = $id;";
                delBc.Parameters.AddWithValue("$id", product.Id.ToString());
                delBc.ExecuteNonQuery();
            }

            foreach (var bc in snapshot.Barcodes)
            {
                using var up = _connection.CreateCommand();
                up.Transaction = tx;
                up.CommandText =
                    "INSERT INTO barcodes (code, product_id, unit_name, qty_in_base) VALUES ($code, $pid, $unit, $qty) " +
                    "ON CONFLICT(code) DO UPDATE SET product_id = $pid, unit_name = $unit, qty_in_base = $qty;";
                up.Parameters.AddWithValue("$code", bc.Code);
                up.Parameters.AddWithValue("$pid", bc.ProductId.ToString());
                up.Parameters.AddWithValue("$unit", bc.UnitName);
                up.Parameters.AddWithValue("$qty", bc.QtyInBase.ToString(CultureInfo.InvariantCulture));
                up.ExecuteNonQuery();
            }

            foreach (var customer in snapshot.Customers)
            {
                using var up = _connection.CreateCommand();
                up.Transaction = tx;
                up.CommandText =
                    "INSERT INTO customers (id, json) VALUES ($id, $json) ON CONFLICT(id) DO UPDATE SET json = $json;";
                up.Parameters.AddWithValue("$id", customer.Id.ToString());
                up.Parameters.AddWithValue("$json", JsonSerializer.Serialize(customer, Json));
                up.ExecuteNonQuery();
            }

            foreach (var approver in snapshot.Approvers)
            {
                using var up = _connection.CreateCommand();
                up.Transaction = tx;
                up.CommandText =
                    "INSERT INTO approvers (user_id, json) VALUES ($id, $json) ON CONFLICT(user_id) DO UPDATE SET json = $json;";
                up.Parameters.AddWithValue("$id", approver.UserId.ToString());
                up.Parameters.AddWithValue("$json", JsonSerializer.Serialize(approver, Json));
                up.ExecuteNonQuery();
            }

            foreach (var perm in snapshot.Permissions)
            {
                using var up = _connection.CreateCommand();
                up.Transaction = tx;
                up.CommandText =
                    "INSERT INTO permissions (role, key, mode) VALUES ($role, $key, $mode) " +
                    "ON CONFLICT(role, key) DO UPDATE SET mode = $mode;";
                up.Parameters.AddWithValue("$role", perm.Role.ToString());
                up.Parameters.AddWithValue("$key", perm.Key.ToString());
                up.Parameters.AddWithValue("$mode", perm.Mode.ToString());
                up.ExecuteNonQuery();
            }

            using var settings = _connection.CreateCommand();
            settings.Transaction = tx;
            settings.CommandText =
                "INSERT INTO settings (id, json) VALUES (1, $json) ON CONFLICT(id) DO UPDATE SET json = $json;";
            settings.Parameters.AddWithValue("$json", JsonSerializer.Serialize(snapshot.Settings, Json));
            settings.ExecuteNonQuery();

            using var meta = _connection.CreateCommand();
            meta.Transaction = tx;
            meta.CommandText = "UPDATE catalog_meta SET version = $version, terminal_json = $terminal WHERE id = 1;";
            meta.Parameters.AddWithValue("$version", snapshot.Version);
            meta.Parameters.AddWithValue("$terminal", JsonSerializer.Serialize(snapshot.Terminal, Json));
            meta.ExecuteNonQuery();
        }, cancellationToken);

    public Task<CounterProductDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM products WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", productId.ToString());
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<CounterProductDto>(json, Json);
        }, cancellationToken);

    public Task<BarcodeLookupDto?> GetProductByBarcodeAsync(string code, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "SELECT p.json, b.unit_name, b.qty_in_base FROM barcodes b " +
                "JOIN products p ON p.id = b.product_id WHERE b.code = $code;";
            cmd.Parameters.AddWithValue("$code", Pricing.Ean13.Normalize(code) ?? "");
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var product = JsonSerializer.Deserialize<CounterProductDto>(reader.GetString(0), Json)!;
            var unitName = reader.GetString(1);
            var qty = decimal.Parse(reader.GetString(2), CultureInfo.InvariantCulture);
            return new BarcodeLookupDto(product, unitName, qty);
        }, cancellationToken);

    public Task<IReadOnlyList<CounterProductDto>> LookupByNameAsync(string term, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "SELECT json FROM products WHERE name LIKE $term OR sku LIKE $term ORDER BY name LIMIT 50;";
            cmd.Parameters.AddWithValue("$term", "%" + term + "%");
            return ReadList<CounterProductDto>(cmd);
        }, cancellationToken);

    public Task<IReadOnlyList<CustomerDto>> GetCustomersAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM customers ORDER BY json;";
            return ReadList<CustomerDto>(cmd);
        }, cancellationToken);

    public Task<StoreSettingsDto?> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM settings WHERE id = 1;";
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<StoreSettingsDto>(json, Json);
        }, cancellationToken);

    public Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT role, key, mode FROM permissions;";
            using var reader = cmd.ExecuteReader();
            var list = new List<PermissionDto>();
            while (reader.Read())
            {
                list.Add(new PermissionDto(
                    Enum.Parse<UserRole>(reader.GetString(0)),
                    Enum.Parse<PermissionKey>(reader.GetString(1)),
                    Enum.Parse<PermissionMode>(reader.GetString(2))));
            }

            return (IReadOnlyList<PermissionDto>)list;
        }, cancellationToken);

    public Task<TerminalDto?> GetTerminalAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT terminal_json FROM catalog_meta WHERE id = 1;";
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<TerminalDto>(json, Json);
        }, cancellationToken);

    public Task<ApproverPinDto?> GetApproverAsync(Guid userId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM approvers WHERE user_id = $id;";
            cmd.Parameters.AddWithValue("$id", userId.ToString());
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<ApproverPinDto>(json, Json);
        }, cancellationToken);

    public Task<IReadOnlyList<ApproverInfo>> GetApproversAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM approvers ORDER BY json;";
            // Project to ApproverInfo so the PIN hash never leaves the store for the picker UI.
            return (IReadOnlyList<ApproverInfo>)ReadList<ApproverPinDto>(cmd)
                .Select(a => new ApproverInfo(a.UserId, a.DisplayName, a.Role))
                .ToList();
        }, cancellationToken);

    public Task<long> GetCatalogVersionAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT version FROM catalog_meta WHERE id = 1;";
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken);

    // --- Counters -----------------------------------------------------------

    public Task SeedCountersAsync(long nextSiNumber, int nextShiftNumber, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO counters (id, next_si, next_shift) VALUES (1, $si, $shift);";
            cmd.Parameters.AddWithValue("$si", nextSiNumber);
            cmd.Parameters.AddWithValue("$shift", nextShiftNumber);
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<CounterState> GetCountersAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT next_si, next_shift FROM counters WHERE id = 1;";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                return new CounterState(1, 1);
            }

            return new CounterState(reader.GetInt64(0), reader.GetInt32(1));
        }, cancellationToken);

    public Task<long> NextSiNumberAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE counters SET next_si = next_si + 1 WHERE id = 1 RETURNING next_si - 1;";
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken);

    public Task<int> NextShiftNumberAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE counters SET next_shift = next_shift + 1 WHERE id = 1 RETURNING next_shift - 1;";
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken);

    // --- Queue --------------------------------------------------------------

    public Task<QueuedOp> EnqueueAsync(SyncOperationDto operation, string label, decimal amount, DateTime createdAt, CancellationToken cancellationToken = default) =>
        WithTransaction(tx => EnqueueCore(operation, label, amount, createdAt, tx), cancellationToken);

    public Task<QueuedOp> EnqueueSaleAsync(SyncOperationDto operation, string label, decimal amount, DateTime createdAt, CancellationToken cancellationToken = default) =>
        // A dedicated durable commit so the receipt is only printed once the sale is safely persisted.
        WithTransaction(tx => EnqueueCore(operation, label, amount, createdAt, tx), cancellationToken);

    private QueuedOp EnqueueCore(SyncOperationDto operation, string label, decimal amount, DateTime createdAt, SqliteTransaction tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT INTO op_queue (client_id, kind, json, label, amount, created_at) " +
            "VALUES ($cid, $kind, $json, $label, $amount, $created) RETURNING seq;";
        cmd.Parameters.AddWithValue("$cid", operation.ClientId.ToString());
        cmd.Parameters.AddWithValue("$kind", operation.Kind.ToString());
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(operation, Json));
        cmd.Parameters.AddWithValue("$label", label);
        cmd.Parameters.AddWithValue("$amount", amount.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$created", createdAt.ToString("O", CultureInfo.InvariantCulture));
        var seq = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);

        var stored = operation with { Seq = seq };
        return new QueuedOp(stored, label, amount, createdAt);
    }

    public Task<IReadOnlyList<QueuedOp>> GetPendingAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "SELECT seq, json, label, amount, created_at FROM op_queue " +
                "WHERE done = 0 AND rejected = 0 ORDER BY seq;";
            using var reader = cmd.ExecuteReader();
            var list = new List<QueuedOp>();
            while (reader.Read())
            {
                var op = JsonSerializer.Deserialize<SyncOperationDto>(reader.GetString(1), Json)! with { Seq = reader.GetInt64(0) };
                list.Add(new QueuedOp(
                    op,
                    reader.GetString(2),
                    decimal.Parse(reader.GetString(3), CultureInfo.InvariantCulture),
                    DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
            }

            return (IReadOnlyList<QueuedOp>)list;
        }, cancellationToken);

    public Task MarkDoneAsync(Guid clientId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE op_queue SET done = 1, rejected = 0, message = NULL WHERE client_id = $cid;";
            cmd.Parameters.AddWithValue("$cid", clientId.ToString());
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task MarkRejectedAsync(Guid clientId, string message, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE op_queue SET rejected = 1, done = 0, message = $msg WHERE client_id = $cid;";
            cmd.Parameters.AddWithValue("$cid", clientId.ToString());
            cmd.Parameters.AddWithValue("$msg", message);
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<IReadOnlyList<string>> GetRejectedMessagesAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT message FROM op_queue WHERE rejected = 1 AND message IS NOT NULL ORDER BY seq;";
            using var reader = cmd.ExecuteReader();
            var list = new List<string>();
            while (reader.Read())
            {
                list.Add(reader.GetString(0));
            }

            return (IReadOnlyList<string>)list;
        }, cancellationToken);

    // --- Sync mark ----------------------------------------------------------

    public Task<SyncMark> GetSyncMarkAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT version, last_sync_at FROM catalog_meta WHERE id = 1;";
            using var reader = cmd.ExecuteReader();
            reader.Read();
            var version = reader.GetInt64(0);
            DateTime? at = reader.IsDBNull(1)
                ? null
                : DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            return new SyncMark(version, at);
        }, cancellationToken);

    public Task SetSyncMarkAsync(long version, DateTime lastSyncAt, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE catalog_meta SET version = $version, last_sync_at = $at WHERE id = 1;";
            cmd.Parameters.AddWithValue("$version", version);
            cmd.Parameters.AddWithValue("$at", lastSyncAt.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    // --- Price changes ------------------------------------------------------

    public Task AddPriceChangesAsync(IReadOnlyList<PriceChangeDto> changes, CancellationToken cancellationToken = default) =>
        WithTransaction(tx =>
        {
            foreach (var change in changes)
            {
                using var cmd = _connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO price_changes (json) VALUES ($json);";
                cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(change, Json));
                cmd.ExecuteNonQuery();
            }
        }, cancellationToken);

    public Task<IReadOnlyList<PriceChangeDto>> GetPriceChangesAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM price_changes ORDER BY id;";
            return ReadList<PriceChangeDto>(cmd);
        }, cancellationToken);

    public Task ClearPriceChangesAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            Execute("DELETE FROM price_changes;");
            return 0;
        }, cancellationToken);

    // --- Current cashier ----------------------------------------------------

    public Task SetCashierAsync(Guid userId, string name, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE session SET cashier_id = $id, cashier_name = $name WHERE id = 1;";
            cmd.Parameters.AddWithValue("$id", userId.ToString());
            cmd.Parameters.AddWithValue("$name", name);
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<CashierRef?> GetCashierAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT cashier_id, cashier_name FROM session WHERE id = 1;";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(0))
            {
                return null;
            }

            return new CashierRef(Guid.Parse(reader.GetString(0)), reader.GetString(1));
        }, cancellationToken);

    // --- Open local shift ---------------------------------------------------

    public Task SetOpenShiftAsync(ShiftDto shift, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "INSERT INTO open_shift (id, shift_id, json) VALUES (1, $sid, $json) " +
                "ON CONFLICT(id) DO UPDATE SET shift_id = $sid, json = $json;";
            cmd.Parameters.AddWithValue("$sid", shift.Id.ToString());
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(shift, Json));
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<ShiftDto?> GetOpenShiftAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM open_shift WHERE id = 1;";
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<ShiftDto>(json, Json);
        }, cancellationToken);

    public Task ClearOpenShiftAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            Execute("DELETE FROM open_shift; DELETE FROM held_counter;");
            return 0;
        }, cancellationToken);

    // --- Stored receipts ----------------------------------------------------

    public Task SaveReceiptAsync(ReceiptDto receipt, Guid shiftId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "INSERT INTO receipts (sale_id, shift_id, json) VALUES ($sid, $shift, $json) " +
                "ON CONFLICT(sale_id) DO UPDATE SET shift_id = $shift, json = $json;";
            cmd.Parameters.AddWithValue("$sid", receipt.Id.ToString());
            cmd.Parameters.AddWithValue("$shift", shiftId.ToString());
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(receipt, Json));
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<ReceiptDto?> GetReceiptAsync(Guid saleId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM receipts WHERE sale_id = $sid;";
            cmd.Parameters.AddWithValue("$sid", saleId.ToString());
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<ReceiptDto>(json, Json);
        }, cancellationToken);

    public Task<ReceiptDto?> GetLastReceiptAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM receipts ORDER BY ord DESC LIMIT 1;";
            var json = cmd.ExecuteScalar() as string;
            return json is null ? null : JsonSerializer.Deserialize<ReceiptDto>(json, Json);
        }, cancellationToken);

    public Task<IReadOnlyList<ReceiptDto>> GetShiftReceiptsAsync(Guid shiftId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM receipts WHERE shift_id = $shift ORDER BY ord;";
            cmd.Parameters.AddWithValue("$shift", shiftId.ToString());
            return ReadList<ReceiptDto>(cmd);
        }, cancellationToken);

    // --- Held sales ---------------------------------------------------------

    public Task<int> NextHeldNumberAsync(Guid shiftId, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            // Reset the counter when the shift changes, then hand out the next number.
            cmd.CommandText =
                "INSERT INTO held_counter (id, shift_id, n) VALUES (1, $sid, 1) " +
                "ON CONFLICT(id) DO UPDATE SET n = CASE WHEN held_counter.shift_id = $sid THEN held_counter.n + 1 ELSE 1 END, " +
                "shift_id = $sid RETURNING n;";
            cmd.Parameters.AddWithValue("$sid", shiftId.ToString());
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken);

    public Task SaveHeldSaleAsync(HeldSaleDto held, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText =
                "INSERT INTO held_sales (id, json) VALUES ($id, $json) ON CONFLICT(id) DO UPDATE SET json = $json;";
            cmd.Parameters.AddWithValue("$id", held.Id.ToString());
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(held, Json));
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task<IReadOnlyList<HeldSaleDto>> GetHeldSalesAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT json FROM held_sales ORDER BY ord;";
            return ReadList<HeldSaleDto>(cmd);
        }, cancellationToken);

    public Task DeleteHeldSaleAsync(Guid id, CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM held_sales WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
            return 0;
        }, cancellationToken);

    public Task ClearHeldSalesAsync(CancellationToken cancellationToken = default) =>
        WithGate(() =>
        {
            Execute("DELETE FROM held_sales;");
            return 0;
        }, cancellationToken);

    // --- Helpers ------------------------------------------------------------

    private static IReadOnlyList<T> ReadList<T>(SqliteCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Json)!);
        }

        return list;
    }

    private void Execute(string sql, SqliteTransaction? tx = null)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private async Task<T> WithGate<T>(Func<T> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return work();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WithTransaction(Action<SqliteTransaction> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var tx = _connection.BeginTransaction();
            work(tx);
            tx.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<QueuedOp> WithTransaction(Func<SqliteTransaction, QueuedOp> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var tx = _connection.BeginTransaction();
            var result = work(tx);
            tx.Commit();
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
        _gate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}

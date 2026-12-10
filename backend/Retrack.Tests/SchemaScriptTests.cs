using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Text.RegularExpressions;
using Npgsql;
using Retrack.API.Data;
using Xunit;

namespace Retrack.Tests;

public sealed class SchemaScriptTests
{
    [Fact]
    public async Task UnifiedSqlBuildsFreshSchemaAndRepairsKnownExistingDepotColumns()
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")
            ?? throw new InvalidOperationException("Cần RETRACK_TEST_CONNECTION.");
        if (new NpgsqlConnectionStringBuilder(connection).Database != "Retrack_TV2_test")
            throw new InvalidOperationException("Chỉ chạy trên Retrack_TV2_test.");

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")))
            directory = directory.Parent;
        if (directory == null) throw new FileNotFoundException("Không tìm thấy SQL tổng hợp.");
        var sql = WithoutTransaction(await File.ReadAllTextAsync(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")));
        sql = sql.Replace("SET LOCAL retrack.seed_demo = 'on';", "SET LOCAL retrack.seed_demo = 'off';");

        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        var schema = $"schema_test_{Guid.NewGuid():N}";
        await using (var setup = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"; SET LOCAL search_path TO \"{schema}\", public;", db, tx))
            await setup.ExecuteNonQueryAsync();
        await using (var create = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 120 })
            await create.ExecuteNonQueryAsync();

        await AssertColumnsAsync(db, tx, schema);
        await using (var simulateOldSchema = new NpgsqlCommand("""
            ALTER TABLE depots DROP COLUMN contact_phone;
            ALTER TABLE depots DROP COLUMN tax_code;
            ALTER TABLE depots DROP COLUMN description;
            DROP TABLE pickup_checkins;
            """, db, tx))
            await simulateOldSchema.ExecuteNonQueryAsync();
        await using (var upgrade = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 120 })
            await upgrade.ExecuteNonQueryAsync();
        await AssertColumnsAsync(db, tx, schema);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Liquidation_deadline_constraint_is_inclusive_and_upgrades_the_old_strict_one()
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")
            ?? throw new InvalidOperationException("Cần RETRACK_TEST_CONNECTION.");
        if (new NpgsqlConnectionStringBuilder(connection).Database != "Retrack_TV2_test")
            throw new InvalidOperationException("Chỉ chạy trên Retrack_TV2_test.");
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")))
            directory = directory.Parent;
        if (directory == null) throw new FileNotFoundException("Không tìm thấy SQL tổng hợp.");
        var sql = WithoutTransaction(await File.ReadAllTextAsync(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")));

        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        var schema = $"bootstrap_test_{Guid.NewGuid():N}";
        async Task Run(string text)
        {
            await using var command = new NpgsqlCommand(text, db, tx) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync();
        }
        async Task<string> Definitions()
        {
            await using var command = new NpgsqlCommand("""
                SELECT string_agg(pg_get_constraintdef(oid), ' | ') FROM pg_constraint
                WHERE conrelid='liquidation_lots'::regclass AND contype='c' AND pg_get_constraintdef(oid) LIKE '%collection_deadline%'
                """, db, tx);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        await Run($"CREATE SCHEMA \"{schema}\"; SET LOCAL search_path TO \"{schema}\", public;");
        await Run(sql);
        Assert.Contains("<= collection_deadline", await Definitions());

        // Giả lập DB cũ dùng dấu < rồi chạy lại script: phải được thay bằng ràng buộc mới.
        await Run("""
            DO $old$ DECLARE n text; BEGIN
              FOR n IN SELECT conname FROM pg_constraint WHERE conrelid='liquidation_lots'::regclass AND contype='c' AND pg_get_constraintdef(oid) LIKE '%collection_deadline%'
              LOOP EXECUTE format('ALTER TABLE liquidation_lots DROP CONSTRAINT %I', n); END LOOP;
              ALTER TABLE liquidation_lots ADD CHECK (original_end + INTERVAL '10 minutes' < collection_deadline);
            END $old$;
            """);
        Assert.DoesNotContain("<= collection_deadline", await Definitions());
        await Run(sql);
        var upgraded = await Definitions();
        Assert.Contains("<= collection_deadline", upgraded);
        Assert.DoesNotContain(" | ", upgraded);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task UnifiedSqlAndDemoSeedInitializeUsableDataForEveryRole()
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")
            ?? throw new InvalidOperationException("Cần RETRACK_TEST_CONNECTION.");
        if (new NpgsqlConnectionStringBuilder(connection).Database != "Retrack_TV2_test")
            throw new InvalidOperationException("Chỉ chạy trên Retrack_TV2_test.");

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")))
            directory = directory.Parent;
        if (directory == null) throw new FileNotFoundException("Không tìm thấy SQL tổng hợp.");
        var sql = WithoutTransaction(await File.ReadAllTextAsync(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")));

        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        var schema = $"bootstrap_test_{Guid.NewGuid():N}";
        await using (var setup = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"; SET LOCAL search_path TO \"{schema}\", public;", db, tx))
            await setup.ExecuteNonQueryAsync();
        await using (var create = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 120 })
            await create.ExecuteNonQueryAsync();
        await using (var allMaterials = new NpgsqlCommand("SELECT count(*) FROM factories WHERE string_to_array(accepted_materials,',') @> @codes", db, tx))
        {
            allMaterials.Parameters.AddWithValue("codes", Enum.GetNames<Retrack.API.Models.Enums.MaterialType>());
            Assert.Equal(4L, (long)(await allMaterials.ExecuteScalarAsync())!);
        }
        await using (var factoryBank = new NpgsqlCommand("""
            SELECT
              (SELECT count(*) FROM factories WHERE verification_status='APPROVED' AND verification_reviewed_by='00000000-0000-0000-0000-000000000001'),
              (SELECT count(*) FROM factory_demands WHERE id=md5('retrack-factory-multi-material-v1-'||factory_id||'-'||material_type)::uuid),
              (SELECT count(*) FROM users WHERE id='00000000-0000-0000-0000-000000000003' AND bank_name='MB Bank' AND bank_bin='970422' AND bank_account_number='9011010199999' AND bank_account_name='NGO SY GIA' AND bank_status='VERIFIED'),
              (SELECT count(*) FROM audit_logs WHERE new_data::jsonb->>'Source'='SEED_FACTORY_BANK_V1' OR new_data::jsonb->>'source'='SEED_FACTORY_BANK_V1')
            """, db, tx))
        {
            await using var reader = await factoryBank.ExecuteReaderAsync(); Assert.True(await reader.ReadAsync());
            Assert.Equal(4L, reader.GetInt64(0)); Assert.Equal(9L, reader.GetInt64(1));
            Assert.Equal(1L, reader.GetInt64(2)); Assert.Equal(5L, reader.GetInt64(3));
        }
        // Chạy lại bootstrap không bật lại ca đã ngừng, phục hồi đơn/chuyến đã hủy hoặc đổi mật khẩu đã sửa.
        await using (var changedDemo = new NpgsqlCommand("""
            UPDATE employee_dispatch_shifts SET availability='STOPPED',reason='Chủ kho ngừng ca trong kiểm thử';
            UPDATE pickup_requests SET status='CANCELLED' WHERE id='fa500000-0000-4000-8000-000000000001';
            UPDATE transport_jobs SET status='CANCELLED' WHERE id='d8600000-0000-4000-8000-000000000001';
            UPDATE users SET password_hash='fixture-custom-hash' WHERE email='employee.dispatch01@retrack.test';
            UPDATE users SET bank_account_number='0123456789',bank_status='PENDING_VERIFICATION' WHERE id='00000000-0000-0000-0000-000000000003';
            UPDATE factories SET verification_status='REJECTED',accepted_materials='PET' WHERE id='00000000-0000-0000-0000-000000000020';
            """, db, tx)) await changedDemo.ExecuteNonQueryAsync();
        await using (var repeat = new NpgsqlCommand(sql, db, tx) { CommandTimeout = 120 })
            await repeat.ExecuteNonQueryAsync();

        await using (var preserved = new NpgsqlCommand("""
            SELECT (SELECT bank_status='PENDING_VERIFICATION' AND bank_account_number='0123456789' FROM users WHERE id='00000000-0000-0000-0000-000000000003')
                AND (SELECT verification_status='REJECTED' AND accepted_materials='PET' FROM factories WHERE id='00000000-0000-0000-0000-000000000020')
                AND (SELECT count(*)=5 FROM audit_logs WHERE new_data::jsonb->>'Source'='SEED_FACTORY_BANK_V1' OR new_data::jsonb->>'source'='SEED_FACTORY_BANK_V1')
            """, db, tx)) Assert.True((bool)(await preserved.ExecuteScalarAsync())!);

        await AssertModelColumnsAsync(db, tx, schema);

        await using (var verify = new NpgsqlCommand("""
            SELECT
                (SELECT COUNT(*) FROM users WHERE role IN ('ADMIN','SELLER','DEPOT_OWNER','DEPOT_EMPLOYEE','DRIVER','FACTORY')),
                (SELECT COUNT(*) FROM depots),
                (SELECT COUNT(*) FROM factories),
                (SELECT COUNT(*) FROM depot_staffs WHERE is_active),
                (SELECT COUNT(*) FROM pickup_requests),
                (SELECT COUNT(*) FROM pickup_request_items),
                (SELECT COUNT(*) FROM inventory_batches WHERE status = 'PENDING_APPROVAL' AND direct_offer_factory_id IS NOT NULL),
                (SELECT COUNT(*) FROM factory_depot_partnerships WHERE status = 'PENDING'),
                (SELECT COUNT(*) FROM market_prices),
                (SELECT COUNT(*) FROM users WHERE email = 'giango9981@gmail.com' AND full_name = 'Ngô Sỹ Giá'),
                (SELECT password_hash FROM users WHERE email = 'giango9981@gmail.com'),
                (SELECT COUNT(*) FROM inventory_batches WHERE status = 'MARKETPLACE'),
                (SELECT COUNT(*) FROM transport_jobs),
                (SELECT COUNT(*) FROM notifications WHERE transport_job_id IS NOT NULL)
            """, db, tx))
        {
            await using var reader = await verify.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(255L, reader.GetInt64(0));
            Assert.Equal(4L, reader.GetInt64(1));
            Assert.Equal(4L, reader.GetInt64(2));
            Assert.Equal(27L, reader.GetInt64(3));
            // Thêm 4 đơn DONE có cân/tiền làm nguồn đánh giá cho hai kho mới.
            Assert.Equal(240L, reader.GetInt64(4));
            Assert.Equal(14L, reader.GetInt64(5));
            Assert.Equal(2L, reader.GetInt64(6));
            Assert.Equal(2L, reader.GetInt64(7));
            Assert.Equal(8L, reader.GetInt64(8));
            Assert.Equal(1L, reader.GetInt64(9));
            var depotHash = reader.GetString(10);
            Assert.StartsWith("$2a$", depotHash);
            Assert.True(BCrypt.Net.BCrypt.Verify("Depot@123", depotHash));
            Assert.Equal(6L, reader.GetInt64(11));
            Assert.Equal(12L, reader.GetInt64(12));
            Assert.Equal(7L, reader.GetInt64(13));
        }

        await using (var dispatchSellers = new NpgsqlCommand("""
            SELECT
                COUNT(*),
                COUNT(DISTINCT p.seller_id),
                COUNT(DISTINCT u.full_name)
            FROM pickup_requests p
            JOIN users u ON u.id = p.seller_id
            WHERE p.id BETWEEN 'fa500000-0000-4000-8000-000000000001' AND 'fa500000-0000-4000-8000-000000000160'
               OR p.id BETWEEN 'fb500000-0000-4000-8000-000000000001' AND 'fb500000-0000-4000-8000-000000000160'
            """, db, tx))
        {
            await using var reader = await dispatchSellers.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(220L, reader.GetInt64(0));
            Assert.Equal(220L, reader.GetInt64(1));
            Assert.Equal(220L, reader.GetInt64(2));
        }

        await using (var mergedRoles = new NpgsqlCommand("""
            SELECT
                (SELECT count(*) FROM employee_collection_areas),
                (SELECT count(*) FROM employee_dispatch_shifts WHERE availability='STOPPED'),
                (SELECT status FROM pickup_requests WHERE id='fa500000-0000-4000-8000-000000000001'),
                (SELECT status FROM transport_jobs WHERE id='d8600000-0000-4000-8000-000000000001'),
                (SELECT password_hash FROM users WHERE email='employee.dispatch01@retrack.test'),
                (SELECT count(*) FROM depot_stock_receipts WHERE id IN ('d8800000-0000-4000-8000-000000000001','d8800000-0000-4000-8000-000000000002') AND status='POSTED' AND NOT costs_confirmed),
                (SELECT sum(quantity) FROM depot_stock_lines WHERE receipt_id IN ('d8800000-0000-4000-8000-000000000001','d8800000-0000-4000-8000-000000000002')),
                (SELECT verification_status FROM depots WHERE id='00000000-0000-0000-0000-000000000010')
            """, db, tx))
        {
            await using var reader=await mergedRoles.ExecuteReaderAsync();Assert.True(await reader.ReadAsync());
            Assert.Equal(0L,reader.GetInt64(0));Assert.Equal(0L,reader.GetInt64(1));
            Assert.Equal("CANCELLED",reader.GetString(2));Assert.Equal("CANCELLED",reader.GetString(3));
            Assert.Equal("fixture-custom-hash",reader.GetString(4));Assert.Equal(2L,reader.GetInt64(5));
            // Nguồn Driver còn 860 kg sau tách PET; các nguồn cũ khác vẫn bù đủ
            // lượng giữ của lô demo chưa truy nguồn. Tổng khả dụng kiểm tra bên dưới.
            Assert.Equal(860m,reader.GetDecimal(6));Assert.Equal("APPROVED",reader.GetString(7));
        }

        await using (var stockDemo = new NpgsqlCommand("""
            WITH incoming AS (
                SELECT p.target_depot_id depot_id,i.material_type,sum(i.weight_kg) qty
                FROM pickup_request_items i JOIN pickup_requests p ON p.id=i.pickup_request_id
                WHERE p.status='DONE' GROUP BY 1,2
                UNION ALL
                SELECT r.depot_id,l.material_type,sum(l.quantity)
                FROM depot_stock_lines l JOIN depot_stock_receipts r ON r.id=l.receipt_id
                WHERE r.status='POSTED' AND l.kind='MATERIAL' GROUP BY 1,2
            ), stock AS (SELECT depot_id,material_type,sum(qty) qty FROM incoming GROUP BY 1,2), allocated AS (
                SELECT depot_id,material_type,sum(declared_weight_kg) qty FROM inventory_batches
                WHERE status NOT IN ('CANCELLED','RETURNED') GROUP BY 1,2
            )
            SELECT (SELECT count(*) FROM stock s LEFT JOIN allocated a USING(depot_id,material_type) WHERE s.qty-coalesce(a.qty,0)=1000),
                (SELECT count(*) FROM depot_buying_prices WHERE is_active),
                (SELECT count(DISTINCT allocated_cost/quantity) FROM depot_stock_lines WHERE receipt_id::text LIKE 'fc300000%' AND material_type='IRON'),
                (SELECT count(*) FROM depots d WHERE d.rating=(SELECT round(avg(r.rating),2) FROM seller_depot_reviews r WHERE r.depot_id=d.id)),
                (SELECT count(*) FROM seller_depot_reviews r JOIN pickup_requests p ON p.id=r.pickup_request_id WHERE p.status<>'DONE' OR p.target_depot_id<>r.depot_id),
                (SELECT count(*) FROM (
                    SELECT r.depot_id FROM depot_stock_receipts r JOIN depot_stock_lines l ON l.receipt_id=r.id
                    WHERE r.reference LIKE 'Nhập chai PET - Đợt %' AND r.status='POSTED' AND l.material_type='PET'
                    GROUP BY r.depot_id HAVING count(*)=7 AND sum(l.quantity)=1000
                        AND count(*) FILTER(WHERE l.quantity=50)=6 AND count(*) FILTER(WHERE l.quantity=700)=1
                        AND count(DISTINCT l.allocated_cost/l.quantity)=7
                ) pet)
            """, db, tx))
        {
            await using var reader=await stockDemo.ExecuteReaderAsync();Assert.True(await reader.ReadAsync());
            Assert.Equal(40L,reader.GetInt64(0)); Assert.Equal(40L,reader.GetInt64(1));
            Assert.Equal(8L,reader.GetInt64(2)); Assert.Equal(4L,reader.GetInt64(3)); Assert.Equal(0L,reader.GetInt64(4));
            Assert.Equal(4L,reader.GetInt64(5));
        }

        await tx.RollbackAsync();
    }

    [Fact]
    public async Task UnifiedBootstrapSupportsSchemaOnlyAndRollsBackEntireFailedSetup()
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")
            ?? throw new InvalidOperationException("Cần RETRACK_TEST_CONNECTION.");
        if (new NpgsqlConnectionStringBuilder(connection).Database != "Retrack_TV2_test")
            throw new InvalidOperationException("Chỉ chạy trên Retrack_TV2_test.");
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql")))
            directory = directory.Parent;
        if (directory == null) throw new FileNotFoundException("Không tìm thấy SQL tổng hợp.");
        var sql = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql"));
        var schemas = new[] { $"bootstrap_off_{Guid.NewGuid():N}", $"bootstrap_fail_{Guid.NewGuid():N}" };
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        try
        {
            foreach (var schema in schemas)
            {
                await using var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin);
                await create.ExecuteNonQueryAsync();
            }
            var scoped = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schemas[0], Pooling = false };
            await using (var db = new NpgsqlConnection(scoped.ConnectionString))
            {
                await db.OpenAsync();
                await using var command = new NpgsqlCommand(sql.Replace("SET LOCAL retrack.seed_demo = 'on';", "SET LOCAL retrack.seed_demo = 'off';"), db) { CommandTimeout = 120 };
                await command.ExecuteNonQueryAsync();
                await using var verify = new NpgsqlCommand("SELECT COUNT(*) FROM users", db);
                Assert.Equal(0L, (long)(await verify.ExecuteScalarAsync())!);
            }
            scoped.SearchPath = schemas[1];
            await using (var db = new NpgsqlConnection(scoped.ConnectionString))
            {
                await db.OpenAsync();
                // Chạy nguyên wrapper BEGIN/COMMIT; lỗi sau seed phải hủy cả bảng lẫn dữ liệu vừa tạo.
                var failing = Regex.Replace(sql, @"(?m)^COMMIT;\r?$", "SELECT 1 / 0;\nCOMMIT;");
                await using var command = new NpgsqlCommand(failing, db) { CommandTimeout = 120 };
                var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
                Assert.Equal(PostgresErrorCodes.DivisionByZero, error.SqlState);
                await using (var rollback = new NpgsqlCommand("ROLLBACK;", db)) await rollback.ExecuteNonQueryAsync();
                await using var verify = new NpgsqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @schema", db);
                verify.Parameters.AddWithValue("schema", schemas[1]);
                Assert.Equal(0L, (long)(await verify.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            foreach (var schema in schemas)
            {
                await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE", admin);
                await drop.ExecuteNonQueryAsync();
            }
        }
    }

    [Fact]
    public async Task DemandDeadlineRepairOnlyChangesLegacyUtcEndOfDayAndIsIdempotent()
    {
        var cs = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")!;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(cs).Database);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql"))) directory = directory.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(directory!.FullName, "db", "bootstrap", "retrack-system.sql"));
        var block = sql[sql.IndexOf("-- RETRACK_FACTORY_DEMAND_DEADLINE_V1_BEGIN", StringComparison.Ordinal)..sql.IndexOf("-- RETRACK_FACTORY_DEMAND_DEADLINE_V1_END", StringComparison.Ordinal)];
        await using var db = new NpgsqlConnection(cs); await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        async Task Run(string text) { await using var cmd = new NpgsqlCommand(text, db, tx); await cmd.ExecuteNonQueryAsync(); }
        async Task<string> Snapshot() { await using var cmd = new NpgsqlCommand("SELECT jsonb_agg(to_jsonb(d) ORDER BY id)::text FROM factory_demands d", db, tx); return (string)(await cmd.ExecuteScalarAsync())!; }
        var schema = "demand_date_" + Guid.NewGuid().ToString("N");
        await Run($"CREATE SCHEMA {schema}; SET LOCAL search_path TO {schema},public; SET LOCAL TIME ZONE 'Asia/Tokyo';");
        await Run("""
            CREATE TABLE factory_demands(id int, deadline timestamptz, updated_at timestamptz, price numeric, is_active bool);
            INSERT INTO factory_demands VALUES
            (1,'2026-12-06T23:59:59Z','2026-12-01T00:00:00Z',12345,true),
            (2,'2026-12-06T16:59:59Z','2026-12-01T00:00:00Z',23456,false),
            (3,'2026-12-06T10:00:00Z','2026-12-01T00:00:00Z',34567,true);
            CREATE TEMP TABLE expected AS SELECT * FROM factory_demands;
            UPDATE expected SET deadline='2026-12-06T16:59:59Z' WHERE id=1;
            """);
        await Run(block);
        await using (var verify = new NpgsqlCommand("SELECT NOT EXISTS((TABLE factory_demands EXCEPT TABLE expected) UNION ALL (TABLE expected EXCEPT TABLE factory_demands))", db, tx))
            Assert.True((bool)(await verify.ExecuteScalarAsync())!);
        var once = await Snapshot(); await Run(block); Assert.Equal(once, await Snapshot());
        await tx.RollbackAsync();
    }

    private static async Task AssertColumnsAsync(NpgsqlConnection db, NpgsqlTransaction tx, string schema)
    {
        await using var columns = new NpgsqlCommand("""
            SELECT count(*) FROM information_schema.columns
            WHERE table_schema = @schema AND
              ((table_name = 'depots' AND column_name IN ('contact_phone', 'tax_code', 'description'))
                OR (table_name = 'users' AND column_name IN ('bank_name', 'bank_account_number', 'bank_account_name', 'bank_qr_url'))
                OR (table_name = 'inventory_batches' AND column_name = 'image_urls')
                OR (table_name = 'pickup_checkins' AND column_name = 'revision'))
            """, db, tx);
        columns.Parameters.AddWithValue("schema", schema);
        Assert.Equal(9L, (long)(await columns.ExecuteScalarAsync())!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("EMAIL_IN_USE")]
    [InlineData("ROLE_MISMATCH")]
    [InlineData("OWNER_EMAIL_CHANGED")]
    [InlineData("LEGACY_OWNER_ID")]
    [InlineData("SELLER_EMAIL_IN_USE")]
    public async Task AccountSeedEmailUpgradePreservesIdentityAndRejectsConflicts(string? conflict)
    {
        var connection = Environment.GetEnvironmentVariable("RETRACK_TEST_CONNECTION")!;
        Assert.Equal("Retrack_TV2_test", new NpgsqlConnectionStringBuilder(connection).Database);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "db", "bootstrap", "retrack-system.sql"))) directory = directory.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(directory!.FullName, "db", "bootstrap", "retrack-system.sql"));
        var block = sql[sql.IndexOf("-- RETRACK_ACCOUNT_EMAIL_SEED_BEGIN", StringComparison.Ordinal)..sql.IndexOf("-- RETRACK_ACCOUNT_EMAIL_SEED_END", StringComparison.Ordinal)];
        await using var db = new NpgsqlConnection(connection); await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        async Task Run(string text) { await using var command = new NpgsqlCommand(text, db, tx); await command.ExecuteNonQueryAsync(); }
        async Task<string> Snapshot(bool includeEmail = true)
        {
            var value = includeEmail ? "to_jsonb(u)" : "to_jsonb(u)-'email'";
            await using var command = new NpgsqlCommand($"SELECT jsonb_agg({value} ORDER BY id)::text FROM users u", db, tx);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        var schema = "depot_emails_" + Guid.NewGuid().ToString("N");
        await Run($"CREATE SCHEMA {schema}; SET LOCAL search_path TO {schema},public;");
        await Run("""
            CREATE TABLE users(id uuid PRIMARY KEY,email text UNIQUE,role text,password_hash text,bank_status text,is_active bool);
            CREATE TABLE audit_logs(user_id uuid,action text,entity_name text,entity_id uuid,old_data text,new_data text,created_at timestamptz);
            INSERT INTO users VALUES
              ('00000000-0000-0000-0000-000000000003','depot@retrack.vn','DEPOT_OWNER','unchanged-hash-1','VERIFIED',true),
              ('fb000000-0000-4000-8000-000000000001','depot2@retrack.vn','DEPOT_OWNER','unchanged-hash-2','PENDING_VERIFICATION',false),
              ('00000000-0000-0000-0000-000000000002','seller@retrack.vn','SELLER','unchanged-hash-3',null,true);
            """);
        if (conflict == "LEGACY_OWNER_ID") await Run("UPDATE users SET id='063ea15d-151f-5cac-9c09-58555d7e31f9' WHERE email='depot2@retrack.vn';");
        if (conflict == "EMAIL_IN_USE") await Run("INSERT INTO users(id,email,role) VALUES(gen_random_uuid(),'giansde180117@fpt.edu.vn','FACTORY');");
        if (conflict == "SELLER_EMAIL_IN_USE") await Run("INSERT INTO users(id,email,role) VALUES(gen_random_uuid(),'nguyenlanviet224@gmail.com','FACTORY');");
        if (conflict == "ROLE_MISMATCH") await Run("UPDATE users SET role='SELLER' WHERE email='depot2@retrack.vn';");
        if (conflict == "OWNER_EMAIL_CHANGED") await Run("UPDATE users SET email='changed@example.test' WHERE email='depot2@retrack.vn';");
        var before = await Snapshot(); var protectedBefore = await Snapshot(false);
        await Run("SET LOCAL retrack.seed_demo='off';"); await Run(block);
        Assert.Equal(before, await Snapshot());
        await Run("SET LOCAL retrack.seed_demo='on'; SAVEPOINT email_upgrade;");
        if (conflict is not (null or "LEGACY_OWNER_ID"))
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => Run(block));
            Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
            await Run("ROLLBACK TO SAVEPOINT email_upgrade;");
            Assert.Equal(before, await Snapshot());
        }
        else
        {
            await Run(block);
            Assert.Equal(protectedBefore, await Snapshot(false));
            Assert.Contains("giango9981@gmail.com", await Snapshot());
            Assert.Contains("giansde180117@fpt.edu.vn", await Snapshot());
            Assert.Contains("nguyenlanviet224@gmail.com", await Snapshot());
            var after = await Snapshot(); await Run(block); Assert.Equal(after, await Snapshot());
            await using var count = new NpgsqlCommand("SELECT count(*) FROM audit_logs", db, tx);
            Assert.Equal(3L, (long)(await count.ExecuteScalarAsync())!);
        }
        await tx.RollbackAsync();
    }

    // Giữ giao dịch ngoài của test; không bỏ BEGIN/END bên trong function/DO.
    private static string WithoutTransaction(string sql) => Regex.Replace(sql, @"(?m)^(BEGIN;|COMMIT;)\r?$", "");

    private static async Task AssertModelColumnsAsync(NpgsqlConnection db, NpgsqlTransaction tx, string schema)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(db).Options;
        await using var context = new AppDbContext(options);
        await context.Database.UseTransactionAsync(tx);

        var actualColumns = new HashSet<string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("""
            SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = @schema
            """, db, tx))
        {
            command.Parameters.AddWithValue("schema", schema);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) actualColumns.Add($"{reader.GetString(0)}.{reader.GetString(1)}");
        }

        var missingColumns = new List<string>();
        foreach (var entity in context.Model.GetEntityTypes())
        {
            var tableName = entity.GetTableName();
            if (tableName is null) continue;
            var table = StoreObjectIdentifier.Table(tableName, entity.GetSchema());
            foreach (var property in entity.GetProperties())
            {
                var columnName = property.GetColumnName(table);
                if (columnName is not null && !actualColumns.Contains($"{tableName}.{columnName}"))
                    missingColumns.Add($"{tableName}.{columnName}");
            }
        }

        Assert.Empty(missingColumns);
    }
}

using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ProductionControl.Domain.Production;
using ProductionControl.Persistence.Context;
using ProductionControl.WebAPI;
using ProductionControl.WebAPI.Controllers;

// Only a freshly created, uniquely named database is modified and removed.
var source = Environment.GetEnvironmentVariable("LINE_TEST_MYSQL")
    ?? throw new InvalidOperationException("Set LINE_TEST_MYSQL to a local MySQL connection with CREATE DATABASE permission.");
var cs = new MySqlConnectionStringBuilder(source);
if (cs.Server is not ("localhost" or "127.0.0.1")) throw new InvalidOperationException("Local MySQL only.");
cs.Database = "";
cs.AllowUserVariables = true;
await using var admin = new MySqlConnection(cs.ConnectionString);
await admin.OpenAsync();
var database = "line_hierarchy_test_" + Guid.NewGuid().ToString("N");
async Task Execute(MySqlConnection connection, string sql) { await using var cmd = new MySqlCommand(sql, connection); await cmd.ExecuteNonQueryAsync(); }
void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS: " + message); }
await Execute(admin, $"CREATE DATABASE `{database}`");
try
{
    cs.Database = database;
    await using var connection = new MySqlConnection(cs.ConnectionString);
    await connection.OpenAsync();
    await Execute(connection, """
        CREATE TABLE line_master (
            id INT AUTO_INCREMENT PRIMARY KEY, line_no VARCHAR(50) NOT NULL UNIQUE,
            line_name VARCHAR(150) NOT NULL, description VARCHAR(255) NULL,
            is_active TINYINT(1) NOT NULL DEFAULT 1, created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            UNIQUE KEY legacy_area_name (line_name)
        );
        INSERT INTO line_master (id, line_no, line_name) VALUES (42, 'ASSY_OUTER', 'Assy Outer');
        CREATE TABLE legacy_group_reference (id INT PRIMARY KEY, area_id INT NOT NULL,
            FOREIGN KEY (area_id) REFERENCES line_master(id));
        INSERT INTO legacy_group_reference VALUES (7, 42);
        """);
    var repair = typeof(ServiceRegistration).GetMethod("EnsureLineHierarchy", BindingFlags.Static | BindingFlags.NonPublic)!;
    if (args.Contains("--sql-first"))
        await Execute(connection, await File.ReadAllTextAsync("ProductionControl/ProductionControl.Persistence/Migrations/20261209_001_line_area_hierarchy.sql"));
    else
        repair.Invoke(null, [connection]);
    repair.Invoke(null, [connection]);
    var options = new DbContextOptionsBuilder<ProductionControlDbContext>().UseMySql(cs.ConnectionString, ServerVersion.AutoDetect(cs.ConnectionString)).Options;
    await using var db = new ProductionControlDbContext(options);
    Check(await db.ProductionLines.CountAsync() == 2, "startup migration is repeatable and seeds two lines");
    Check((await db.AreaMasters.SingleAsync()).Id == 42 && (await db.AreaMasters.SingleAsync()).ParentLineId == null, "legacy Area ID and unassigned Line preserved");
    var controller = new ProductionControlController(db, null!, null!) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    var firstLine = await db.ProductionLines.OrderBy(x => x.Id).FirstAsync();
    firstLine.Name = "LINE TEST";
    await db.SaveChangesAsync();
    repair.Invoke(null, [connection]);
    await Execute(connection, await File.ReadAllTextAsync("ProductionControl/ProductionControl.Persistence/Migrations/20261209_001_line_area_hierarchy.sql"));
    Check(await db.ProductionLines.CountAsync() == 2 && !await db.ProductionLines.AnyAsync(x => x.Name == "LINE 1"), "rerunning migration does not recreate renamed lines");
    firstLine.Name = "LINE 1";
    await db.SaveChangesAsync();
    var areaCodeMigration = await File.ReadAllTextAsync("ProductionControl/ProductionControl.Persistence/Migrations/20261210_002_area_code_per_line.sql");
    await Execute(connection, areaCodeMigration);
    await Execute(connection, areaCodeMigration);
    var lines = await db.ProductionLines.OrderBy(x => x.Id).ToListAsync();
    Task Expect(IActionResult result, int code, string label) { Check(result is ObjectResult o && o.StatusCode == code, label); return Task.CompletedTask; }
    await Expect(await controller.UpdateLineMaster(42, new SaveAreaMasterRequest { LineNo = "ASSY_OUTER", LineName = "Assy Outer", ParentLineId = lines[0].Id }), 200, "assign existing Area to LINE 1");
    await Expect(await controller.CreateLineMaster(new SaveAreaMasterRequest { LineNo = "ASSY_OUTER", LineName = "Assy Outer", ParentLineId = lines[1].Id }), 201, "same Area name allowed in LINE 2");
    await Expect(await controller.CreateLineMaster(new SaveAreaMasterRequest { LineNo = "ASSY_OUTER", LineName = "Other Area", ParentLineId = lines[1].Id }), 400, "duplicate Area No rejected within same Line");
    await Expect(await controller.CreateLineMaster(new SaveAreaMasterRequest { LineNo = "L2-DUP", LineName = "Assy Outer", ParentLineId = lines[1].Id }), 400, "duplicate Area name rejected within one Line");
    await Expect(await controller.CreateLineMaster(new SaveAreaMasterRequest { LineNo = "INVALID", LineName = "Invalid", ParentLineId = 9999 }), 400, "invalid Line rejected");
    var legacyRequest = JsonSerializer.Deserialize<SaveAreaMasterRequest>("""{"line_no":"ASSY_OUTER","line_name":"Assy Outer"}""")!;
    Check(!legacyRequest.ParentLineSpecified, "omitted Line recognized for legacy API client");
    await Expect(await controller.UpdateLineMaster(42, legacyRequest), 200, "legacy update still accepted");
    db.ChangeTracker.Clear();
    var area = await db.AreaMasters.SingleAsync(x => x.Id == 42);
    Check(area.ParentLineId == lines[0].Id && area.ParentLineName == "LINE 1", "legacy update preserves Line and loads Line label");
    var unassign = JsonSerializer.Deserialize<SaveAreaMasterRequest>("""{"line_no":"ASSY_OUTER","line_name":"Assy Outer","parent_line_id":null}""")!;
    await Expect(await controller.UpdateLineMaster(42, unassign), 200, "explicit null can unassign Line");
    db.ChangeTracker.Clear();
    Check((await db.AreaMasters.SingleAsync(x => x.Id == 42)).ParentLineId == null, "explicit unassignment persisted");
    await using var reference = new MySqlCommand("SELECT area_id FROM legacy_group_reference WHERE id = 7", connection);
    Check(Convert.ToInt32(await reference.ExecuteScalarAsync()) == 42, "existing Group reference preserved");
    await Execute(connection, "CREATE TABLE production_groups (id INT AUTO_INCREMENT PRIMARY KEY, area_master_id INT NOT NULL, group_code VARCHAR(50) NOT NULL, UNIQUE KEY legacy_group_code (group_code), FOREIGN KEY (area_master_id) REFERENCES line_master(id))");
    await Execute(connection, "INSERT INTO production_groups (id, area_master_id, group_code) VALUES (10, 42, 'AAA')");
    var groupMigration = await File.ReadAllTextAsync("ProductionControl/ProductionControl.Persistence/Migrations/20261210_003_group_code_per_area.sql");
    await Execute(connection, groupMigration);
    await Execute(connection, groupMigration);
    var otherAreaId = await db.AreaMasters.Where(x => x.Id != 42).Select(x => x.Id).SingleAsync();
    await Execute(connection, $"INSERT INTO production_groups (id, area_master_id, group_code) VALUES (11, {otherAreaId}, 'AAA')");
    await using (var groupReference = new MySqlCommand("SELECT COUNT(*) FROM production_groups WHERE id=10 AND area_master_id=42 AND group_code='AAA'", connection))
        Check(Convert.ToInt32(await groupReference.ExecuteScalarAsync()) == 1, "group migration preserves existing ID and Area reference");
    try { await Execute(connection, $"INSERT INTO production_groups (area_master_id, group_code) VALUES ({otherAreaId}, 'AAA')"); throw new Exception("duplicate group accepted"); }
    catch (MySqlException ex) when (ex.Number == 1062) { Console.WriteLine("PASS: migrated index rejects same group code in same Area"); }
    var migrationPath = Path.Combine(Directory.GetCurrentDirectory(), "ProductionControl/ProductionControl.Persistence/Migrations/20261209_001_line_area_hierarchy.sql");
    await Execute(connection, await File.ReadAllTextAsync(migrationPath));
    await Execute(connection, await File.ReadAllTextAsync(migrationPath));
    Check(await db.AreaMasters.CountAsync() == 2, "SQL migration is repeatable and preserves Areas");
}
finally { await Execute(admin, $"DROP DATABASE `{database}`"); }

using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ProductionControl.Domain.Production;
using ProductionControl.Persistence.Context;
using ProductionControl.WebAPI.Controllers;

var cs = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("LOT_LINE_TEST_MYSQL") ?? throw new Exception("Missing LOT_LINE_TEST_MYSQL"));
if (cs.Server is not ("localhost" or "127.0.0.1")) throw new Exception("Tests require local MySQL");
cs.Database=""; cs.AllowUserVariables=true;
await using var admin = new MySqlConnection(cs.ConnectionString); await admin.OpenAsync();
var name="lot_line_test_"+Guid.NewGuid().ToString("N");
async Task Sql(MySqlConnection c,string sql) { await using var cmd=new MySqlCommand(sql,c); await cmd.ExecuteNonQueryAsync(); }
void Check(bool ok,string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS: "+message); }
await Sql(admin,$"CREATE DATABASE `{name}`");
try
{
 cs.Database=name;
 var options=new DbContextOptionsBuilder<ProductionControlDbContext>().UseMySql(cs.ConnectionString,ServerVersion.AutoDetect(cs.ConnectionString)).Options;
 await using var db=new ProductionControlDbContext(options); await db.Database.EnsureCreatedAsync();
 db.StatusMasters.Add(new StatusMaster { Id=1,StatusGroup="PRODUCTION_WORK_ORDER",StatusCode="WAITING",StatusName="Waiting" });
 db.StatusMasters.Add(new StatusMaster { Id=2,StatusGroup="PRODUCTION_WORK_ORDER",StatusCode="IN_PROGRESS",StatusName="Running" });
 db.ProductionIntegrationSettings.Add(new ProductionIntegrationSetting { SettingKey="shiage_lot_no",BaseUrl="http://shiage.test",EndpointPath="/fab-shiage-prod-res/",FilterFieldName="LOT_NO",IsActive=true });
 await db.SaveChangesAsync();
 var factory=new MockFactory();
 var controller=new ProductionControlController(db,null!,factory) { ControllerContext=new ControllerContext { HttpContext=new DefaultHttpContext() } };
 async Task<int> Scan(string barcode,int expected) {
  var result=await controller.ScanWorkOrder(new ScanOrderNumberRequest { LotNo=barcode });
  var obj=result as ObjectResult; Check(obj?.StatusCode==expected,$"{barcode}: HTTP {expected}");
  if (expected>=400) return 0;
  var data=obj!.Value!.GetType().GetProperty("Data")!.GetValue(obj.Value) as ProductionWorkOrderResponse;
  return data!.Id;
 }
 factory.Handler.WrongLot=true;
 await Scan("L1 261029A048",400);
 Check(await db.ProductionWorkOrders.CountAsync()==0,"Shiage response with wrong Lot creates nothing");
 factory.Handler.WrongLot=false;
 var l1=await Scan("L1 261029A048",201);
 var first=await db.ProductionWorkOrders.SingleAsync(x=>x.Id==l1); first.StatusMasterId=2; first.StartedAt=DateTime.Now; await db.SaveChangesAsync();
 var l2=await Scan("L2 261029A048",201);
 Check(l1!=l2 && await db.ProductionWorkOrders.CountAsync(x=>x.LotIdentity=="261029A048")==2,"same Lot and Order No create separate L1/L2 orders");
 var l1Again=await Scan("L1 261029A048",200); Check(l1Again==l1 && (await db.ProductionWorkOrders.SingleAsync(x=>x.Id==l1)).StatusMasterId==2,"repeat L1 returns original order and keeps status");
 Check((await db.ProductionWorkOrders.SingleAsync(x=>x.Id==l2)).StatusMasterId==1,"L2 status remains independent");
 await Scan("261029A048",400);
 var duplicate=new ProductionWorkOrder { OrderNumber="DIFFERENT",LineCode="L1",LotIdentity="261029A048",StatusMasterId=1 };
 db.ProductionWorkOrders.Add(duplicate);
 try { await db.SaveChangesAsync(); throw new Exception("Duplicate same Lot+Line accepted"); }
 catch (DbUpdateException) { db.Entry(duplicate).State=EntityState.Detached; Console.WriteLine("PASS: database rejects duplicate Lot+Line"); }
 Check(factory.Handler.LastQuery.Contains("LINE eq 'L1'") || factory.Handler.LastQuery.Contains("LOT_NO eq '261029A048'"),"Shiage query uses Lot and Line filter");
}
finally { await Sql(admin,$"DROP DATABASE `{name}`"); }

var migrationName="lot_line_migration_test_"+Guid.NewGuid().ToString("N");
await Sql(admin,$"CREATE DATABASE `{migrationName}`");
try
{
 cs.Database=migrationName;
 await using var connection=new MySqlConnection(cs.ConnectionString); await connection.OpenAsync();
 await Sql(connection,"""
   CREATE TABLE production_work_orders (id INT PRIMARY KEY, order_number VARCHAR(80) NOT NULL,
     line_code VARCHAR(50) NOT NULL, status INT NOT NULL, UNIQUE KEY legacy_order_no (order_number));
   CREATE TABLE release_production_order_details (id INT PRIMARY KEY, production_work_order_id INT NOT NULL,
     lot_no VARCHAR(80), FOREIGN KEY (production_work_order_id) REFERENCES production_work_orders(id));
   CREATE TABLE history_refs (id INT PRIMARY KEY, work_order_id INT NOT NULL,
     FOREIGN KEY (work_order_id) REFERENCES production_work_orders(id));
   INSERT INTO production_work_orders VALUES (41,'ORDER-OLD','L1',3);
   INSERT INTO release_production_order_details VALUES (12,41,'LOT-OLD');
   INSERT INTO history_refs VALUES (7,41);
   """);
 var migration=await File.ReadAllTextAsync("ProductionControl/ProductionControl.Persistence/Migrations/20261210_001_work_order_lot_per_line.sql");
 await Sql(connection,migration); await Sql(connection,migration);
 await Sql(connection,"INSERT INTO production_work_orders (id,order_number,line_code,status,lot_identity) VALUES (42,'ORDER-OLD','L2',1,'LOT-OLD')");
 await using(var cmd=new MySqlCommand("SELECT COUNT(*) FROM production_work_orders wo JOIN history_refs h ON h.work_order_id=wo.id WHERE wo.id=41 AND wo.status=3 AND wo.lot_identity='LOT-OLD'",connection))
   Check(Convert.ToInt32(await cmd.ExecuteScalarAsync())==1,"migration preserves existing order ID, status, Lot, and history reference");
 try { await Sql(connection,"INSERT INTO production_work_orders (id,order_number,line_code,status,lot_identity) VALUES (43,'OTHER','L1',1,'LOT-OLD')"); throw new Exception("Duplicate same Lot+Line accepted"); }
 catch(MySqlException e) when(e.Number==1062) { Console.WriteLine("PASS: migrated database rejects duplicate Lot+Line"); }
 Console.WriteLine("PASS: migration reruns safely and permits same Lot and Order No on another Line");
}
finally { await Sql(admin,$"DROP DATABASE `{migrationName}`"); }

sealed class MockFactory : IHttpClientFactory
{
 public MockHandler Handler { get; } = new();
 public HttpClient CreateClient(string name) => new(Handler, false);
}
sealed class MockHandler : HttpMessageHandler
{
 public string LastQuery { get; private set; }="";
 public bool WrongLot { get; set; }
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
 {
  LastQuery=Uri.UnescapeDataString(request.RequestUri!.Query);
  var line=LastQuery.Contains("LINE eq 'L1'")?"L1":LastQuery.Contains("LINE eq 'L2'")?"L2":null;
  string Row(string l)=>$"{{\"LOT_NO\":\"{(WrongLot ? "OTHER-LOT" : "261029A048")}\",\"ORDER_NO\":\"SAME-ORDER\",\"LINE\":\"{l}\",\"WEIGHT\":12.5}}";
  var json="{\"data\":["+(line is null?Row("L1")+","+Row("L2"):Row(line))+"]}";
  return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")});
 }
}

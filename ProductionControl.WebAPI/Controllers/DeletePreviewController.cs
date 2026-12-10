using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductionControl.Persistence.Context;
using ProductionControl.WebAPI.Services;

namespace ProductionControl.WebAPI.Controllers;

[ApiController]
[Route("api/admin/delete-preview")]
[RequirePageAccess(adminOnly: true)]
public class DeletePreviewController(ProductionControlDbContext db) : ApiControllerBase
{
    [HttpGet("{kind}/{id:int}")]
    public async Task<IActionResult> Get(string kind, int id)
    {
        var groups = db.ProductionGroups.AsNoTracking().Where(x => false);
        var areas = db.AreaMasters.AsNoTracking().Where(x => false);
        var orders = db.ProductionWorkOrders.AsNoTracking().Where(x => false);
        var operators = db.ProductionActiveOperators.AsNoTracking().Where(x => false);
        var other = new List<string>();
        switch (kind)
        {
            case "line":
                if (!await db.ProductionLines.AnyAsync(x => x.Id == id)) return ApiNotFound();
                areas = db.AreaMasters.AsNoTracking().Where(x => x.ParentLineId == id);
                groups = db.ProductionGroups.AsNoTracking().Where(x => areas.Select(a => a.Id).Contains(x.AreaMasterId));
                orders = db.ProductionWorkOrders.AsNoTracking().Where(x => (x.AreaMasterId.HasValue && areas.Select(a => a.Id).Contains(x.AreaMasterId.Value)) || (x.GroupId.HasValue && groups.Select(g => g.Id).Contains(x.GroupId.Value)));
                operators = db.ProductionActiveOperators.AsNoTracking().Where(x => x.GroupId.HasValue && groups.Select(g => g.Id).Contains(x.GroupId.Value));
                break;
            case "area":
                if (!await db.AreaMasters.AnyAsync(x => x.Id == id)) return ApiNotFound();
                groups = db.ProductionGroups.AsNoTracking().Where(x => x.AreaMasterId == id);
                orders = db.ProductionWorkOrders.AsNoTracking().Where(x => x.AreaMasterId == id || (x.GroupId.HasValue && groups.Select(g => g.Id).Contains(x.GroupId.Value)));
                operators = db.ProductionActiveOperators.AsNoTracking().Where(x => x.GroupId.HasValue && groups.Select(g => g.Id).Contains(x.GroupId.Value));
                break;
            case "group":
                if (!await db.ProductionGroups.AnyAsync(x => x.Id == id)) return ApiNotFound();
                groups = db.ProductionGroups.AsNoTracking().Where(x => x.Id == id);
                orders = db.ProductionWorkOrders.AsNoTracking().Where(x => x.GroupId == id);
                operators = db.ProductionActiveOperators.AsNoTracking().Where(x => x.GroupId == id);
                break;
            case "operator":
                if (!await db.PicCards.AnyAsync(x => x.Id == id)) return ApiNotFound();
                groups = db.ProductionGroups.AsNoTracking().Where(x => db.ProductionGroupMembers.Any(m => m.PicCardId == id && m.GroupId == x.Id));
                operators = db.ProductionActiveOperators.AsNoTracking().Where(x => x.PicCardId == id);
                orders = db.ProductionWorkOrders.AsNoTracking().Where(x => db.ProductionWorkOrderOperators.Any(o => o.PicCardId == id && o.ProductionWorkOrderId == x.Id) || db.ProductionWorkOrderOperatorSnapshots.Any(o => o.PicCardId == id && o.ProductionWorkOrderId == x.Id));
                break;
            case "shift":
                if (!await db.ShiftMasters.AnyAsync(x => x.Id == id)) return ApiNotFound();
                operators = db.ProductionActiveOperators.AsNoTracking().Where(x => x.ShiftMasterId == id);
                orders = db.ProductionWorkOrders.AsNoTracking().Where(x => x.ShiftMasterId == id || db.ProductionWorkOrderOperators.Any(o => o.ShiftMasterId == id && o.ProductionWorkOrderId == x.Id) || db.ProductionWorkOrderOperatorSnapshots.Any(o => o.ShiftMasterId == id && o.ProductionWorkOrderId == x.Id));
                break;
            case "user":
                if (!await db.Users.AnyAsync(x => x.Id == id)) return ApiNotFound();
                var logs = await db.ProductionActivityLogs.CountAsync(x => x.UserId == id);
                if (logs > 0) other.Add($"{logs} riwayat aktivitas user");
                other.Add("Akun Admin dan akun sendiri tidak dapat dihapus.");
                break;
            case "role":
                var role = await db.UserRoles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
                if (role is null) return ApiNotFound();
                var users = await db.Users.AsNoTracking().Where(x => x.RoleId == id || (x.RoleId == null && x.Role == role.RoleCode)).Select(x => x.Username).ToListAsync();
                if (users.Count > 0) other.Add($"User dengan role ini: {string.Join(", ", users)}");
                other.Add("Role bawaan sistem tidak dapat dihapus.");
                break;
            default: return ApiNotFound();
        }
        var areaNames = await areas.Select(x => x.AreaName).ToListAsync();
        var groupNames = await groups.Select(x => x.GroupCode + " - " + x.GroupName).ToListAsync();
        var historyCount = await operators.CountAsync();
        var activeCount = await operators.CountAsync(x => x.IsActive);
        var history = await operators.OrderByDescending(x => x.ScannedAt).Take(200).Select(x => new { id = x.Id, employee_no = x.PicCard!.EmployeeNo, name = x.PicCard.FullName, is_active = x.IsActive, scanned_at = x.ScannedAt }).ToListAsync();
        var orderCount = await orders.CountAsync();
        var orderList = await orders.OrderByDescending(x => x.UpdatedAt).Take(200).Select(x => new { id = x.Id, order_number = x.OrderNumber, line = x.LineCode, status_id = x.StatusMasterId }).ToListAsync();
        return ApiOk(new { areas = areaNames, groups = groupNames, operator_history_count = historyCount, active_operators = activeCount, operator_history = history, work_order_count = orderCount, work_orders = orderList, other });
    }
    [HttpDelete("{kind}/{id:int}/operator-history/{historyId:long}")]
    public async Task<IActionResult> DeleteHistory(string kind, int id, long historyId)
    {
        var item = await db.ProductionActiveOperators.FirstOrDefaultAsync(x => x.Id == historyId);
        if (item is null) return ApiNotFound("Riwayat operator tidak ditemukan.");
        var belongs = kind switch
        {
            "group" => item.GroupId == id,
            "operator" => item.PicCardId == id,
            "shift" => item.ShiftMasterId == id,
            "area" => item.GroupId.HasValue && await db.ProductionGroups.AnyAsync(x => x.Id == item.GroupId && x.AreaMasterId == id),
            "line" => item.GroupId.HasValue && await db.ProductionGroups.AnyAsync(x => x.Id == item.GroupId && x.AreaMaster!.ParentLineId == id),
            _ => false
        };
        if (!belongs) return ApiNotFound("Riwayat tidak terkait dengan data ini.");
        if (item.IsActive) return ApiBadRequest(new ArgumentException("Operator masih aktif. Keluarkan operator dari Workstation terlebih dahulu."));
        if (await db.ProductionWorkOrderOperators.AnyAsync(x => x.ProductionActiveOperatorId == historyId) ||
            await db.ProductionWorkOrderOperatorSnapshots.AnyAsync(x => x.ProductionActiveOperatorId == historyId))
            return ApiBadRequest(new ArgumentException("Riwayat masih digunakan oleh Work Order. Periksa Work Order terkait terlebih dahulu."));
        db.ProductionActiveOperators.Remove(item);
        await db.SaveChangesAsync();
        return ApiOk(new { id = historyId }, "Riwayat operator dihapus.");
    }

}

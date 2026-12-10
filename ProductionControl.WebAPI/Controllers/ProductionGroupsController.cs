using Microsoft.AspNetCore.Mvc;
using ProductionControl.Domain.Production;
using ProductionControl.WebAPI.Services;

namespace ProductionControl.WebAPI.Controllers;

[ApiController]
[Route("api/production/groups")]
public class ProductionGroupsController(ProductionGroupService service) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? areaId, [FromQuery] bool? isActive)
    {
        var groups = await service.ListAsync(areaId, isActive);
        return ApiOk(groups.Select(ToResponse).ToList());
    }

    [RequirePageAccess("group_master")]
    [HttpPost]
    public Task<IActionResult> Create([FromBody] SaveGroupRequest request) => Save(null, request);

    [RequirePageAccess("group_master")]
    [HttpPut("{id:int}")]
    public Task<IActionResult> Update(int id, [FromBody] SaveGroupRequest request) => Save(id, request);

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            if (!await service.DeleteAsync(id)) return ApiNotFound("Group not found.");
            return ApiOk(new { id }, "Group deleted.");
        }
        catch (InvalidOperationException ex) { return ApiBadRequest(new ArgumentException(ex.Message)); }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    private async Task<IActionResult> Save(int? id, SaveGroupRequest request)
    {
        try
        {
            var groupId = await service.SaveAsync(id, request);
            if (!groupId.HasValue) return ApiNotFound("Group not found.");
            return ApiOk(new { id = groupId.Value }, "Group saved.");
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    private static object ToResponse(ProductionGroup group) => new {
        id = group.Id, group_code = group.GroupCode, group_name = group.GroupName,
        area_master_id = group.AreaMasterId, area_name = group.AreaMaster?.AreaName,
        parent_line_id = group.AreaMaster?.ParentLineId, parent_line_name = group.AreaMaster?.ParentLineName,
        workstation = group.Workstation, is_active = group.IsActive,
        members = group.Members.Select(x => new { id = x.PicCardId, name = x.PicCard?.FullName, employee_no = x.PicCard?.EmployeeNo }).ToList()
    };
}

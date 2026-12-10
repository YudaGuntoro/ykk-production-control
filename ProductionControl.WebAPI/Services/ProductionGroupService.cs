using System.Text.Json.Serialization;
using ProductionControl.Domain.Production;

namespace ProductionControl.WebAPI.Services;

public sealed class SaveGroupRequest
{
    [JsonPropertyName("group_code")] public string GroupCode { get; set; } = "";
    [JsonPropertyName("group_name")] public string GroupName { get; set; } = "";
    [JsonPropertyName("area_master_id")] public int AreaMasterId { get; set; }
    [JsonPropertyName("workstation")] public string? Workstation { get; set; }
    [JsonPropertyName("is_active")] public bool IsActive { get; set; } = true;
    [JsonPropertyName("member_ids")] public List<int> MemberIds { get; set; } = [];
}

public sealed class ProductionGroupService(IProductionGroupRepository repository)
{
    public Task<List<ProductionGroup>> ListAsync(int? areaId, bool? isActive) => repository.ListAsync(areaId, isActive);

    public async Task<bool> DeleteAsync(int id)
    {
        var group = await repository.FindForUpdateAsync(id);
        if (group is null) return false;
        if (await repository.HasProductionReferencesAsync(id))
            throw new InvalidOperationException("Group tidak dapat dihapus karena sudah memiliki work order atau riwayat operator.");
        foreach (var member in group.Members.ToList()) repository.RemoveMember(member);
        repository.Remove(group);
        await repository.SaveChangesAsync();
        return true;
    }

    public async Task<int?> SaveAsync(int? id, SaveGroupRequest request)
    {
        var code = request.GroupCode.Trim();
        var name = request.GroupName.Trim();
        if (code.Length == 0 || code.Length > 50 || name.Length > 150 || request.Workstation?.Length > 150)
            throw new ArgumentException("Group code is required and all fields must fit their length limits.");
        if (!await repository.AreaIsActiveAsync(request.AreaMasterId)) throw new ArgumentException("Choose an active area.");
        if (await repository.CodeExistsAsync(code, request.AreaMasterId, id)) throw new ArgumentException("Group code sudah digunakan pada Area ini.");
        var memberIds = request.MemberIds.Distinct().ToArray();
        if (await repository.CountActiveMembersAsync(memberIds) != memberIds.Length) throw new ArgumentException("All members must be active operators.");
        var group = id.HasValue ? await repository.FindForUpdateAsync(id.Value) : new ProductionGroup();
        if (group is null) return null;
        if (!id.HasValue) repository.Add(group);
        group.GroupCode = code;
        group.GroupName = name;
        group.AreaMasterId = request.AreaMasterId;
        group.Workstation = string.IsNullOrWhiteSpace(request.Workstation) ? null : request.Workstation.Trim();
        group.IsActive = request.IsActive;
        foreach (var member in group.Members.Where(x => !memberIds.Contains(x.PicCardId)).ToList()) repository.RemoveMember(member);
        foreach (var memberId in memberIds.Where(memberId => group.Members.All(x => x.PicCardId != memberId)))
            group.Members.Add(new ProductionGroupMember { PicCardId = memberId });
        await repository.SaveChangesAsync();
        return group.Id;
    }
}

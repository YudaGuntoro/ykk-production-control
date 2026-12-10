namespace ProductionControl.Domain.Production;

public interface IProductionGroupRepository
{
    Task<List<ProductionGroup>> ListAsync(int? areaId, bool? isActive);
    Task<bool> AreaIsActiveAsync(int areaId);
    Task<bool> CodeExistsAsync(string code, int areaId, int? exceptId);
    Task<int> CountActiveMembersAsync(int[] memberIds);
    Task<ProductionGroup?> FindForUpdateAsync(int id);
    Task<bool> HasProductionReferencesAsync(int id);
    void Add(ProductionGroup group);
    void RemoveMember(ProductionGroupMember member);
    void Remove(ProductionGroup group);
    Task SaveChangesAsync();
}

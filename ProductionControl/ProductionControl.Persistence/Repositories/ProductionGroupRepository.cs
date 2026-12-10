using Microsoft.EntityFrameworkCore;
using ProductionControl.Domain.Production;
using ProductionControl.Persistence.Context;

namespace ProductionControl.Persistence.Repositories;

public sealed class ProductionGroupRepository(ProductionControlDbContext db) : IProductionGroupRepository
{
    public Task<List<ProductionGroup>> ListAsync(int? areaId, bool? isActive)
    {
        var query = db.ProductionGroups.AsNoTracking().Include(x => x.AreaMaster).Include(x => x.Members).ThenInclude(x => x.PicCard).AsQueryable();
        if (areaId.HasValue) query = query.Where(x => x.AreaMasterId == areaId.Value);
        if (isActive.HasValue) query = query.Where(x => x.IsActive == isActive.Value);
        return query.OrderBy(x => x.GroupName).ToListAsync();
    }

    public Task<bool> AreaIsActiveAsync(int areaId) => db.AreaMasters.AnyAsync(x => x.Id == areaId && x.IsActive);
    public Task<bool> CodeExistsAsync(string code, int areaId, int? exceptId) => db.ProductionGroups.AnyAsync(x => x.GroupCode == code && x.AreaMasterId == areaId && x.Id != exceptId);
    public Task<int> CountActiveMembersAsync(int[] memberIds) => db.PicCards.CountAsync(x => memberIds.Contains(x.Id) && x.IsActive);
    public Task<ProductionGroup?> FindForUpdateAsync(int id) => db.ProductionGroups.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id);
    public async Task<bool> HasProductionReferencesAsync(int id) =>
        await db.ProductionWorkOrders.AnyAsync(x => x.GroupId == id) ||
        await db.ProductionActiveOperators.AnyAsync(x => x.GroupId == id);
    public void Add(ProductionGroup group) => db.ProductionGroups.Add(group);
    public void RemoveMember(ProductionGroupMember member) => db.ProductionGroupMembers.Remove(member);
    public void Remove(ProductionGroup group) => db.ProductionGroups.Remove(group);
    public async Task SaveChangesAsync() => await db.SaveChangesAsync();
}

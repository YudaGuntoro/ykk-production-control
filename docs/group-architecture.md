# Group module architecture

The Group Master module uses the following boundaries:

- `ProductionGroupsController` handles HTTP requests, response formatting, and API errors.
- `ProductionGroupService` validates and applies group changes.
- `IProductionGroupRepository` describes the data operations required by the service.
- `ProductionGroupRepository` implements those operations using EF Core.
- On the frontend, `GroupMasterPage` owns the interface and `groups/groupService.ts` handles API calls and their types.

The group activation and operator workflow remains in `ProductionControlController`. Other modules also continue to access the database directly. They must be migrated individually, with their existing transactions, API contracts, and behavior verified before switching callers.

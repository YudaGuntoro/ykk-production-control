using ProductionControl.WebAPI.Services;
using ProductionControl.Domain.Production;
using ProductionControl.Persistence.Context;
using ProductionControl.WebAPI.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace ProductionControl.WebAPI.Controllers;

[ApiController]
[Route("api/production")]
public class ProductionControlController : ApiControllerBase
{
    private readonly ProductionControlDbContext _db;
    private readonly IWebHostEnvironment _environment;
    private readonly IHttpClientFactory _httpClientFactory;
    private const string ShiageLotNoSettingKey = "shiage_lot_no";
    private const string InternalSystemAuthSettingKey = "internal_system_auth";
    private const string InternalSystemRefreshSettingKey = "internal_system_refresh";
    private static readonly SemaphoreSlim ExternalTokenLock = new(1, 1);
    private static ExternalAuthToken? CachedExternalToken;

    public ProductionControlController(
        ProductionControlDbContext db,
        IWebHostEnvironment environment,
        IHttpClientFactory httpClientFactory)
    {
        _db = db;
        _environment = environment;
        _httpClientFactory = httpClientFactory;
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard([FromQuery] DateTime? date, [FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate, [FromQuery] int? areaId, [FromQuery] int? lineId = null, [FromQuery] int? groupId = null)
    {
        try
        {
            var selectedDate = (startDate ?? date ?? DateTime.Today).Date;
            var lastDate = (endDate ?? date ?? selectedDate).Date;
            if (lastDate < selectedDate) return BadRequest("End date must be on or after start date.");
            if (areaId.HasValue && areaId.Value != -1 && areaId.Value <= 0) return BadRequest("Invalid area.");
            if (lineId.HasValue && lineId.Value != -1 && lineId.Value <= 0) return BadRequest("Invalid line.");
            if (groupId.HasValue && (groupId.Value <= 0 || !areaId.HasValue || areaId.Value == -1)) return BadRequest("Select a valid area for the group.");
            var nextDate = lastDate.AddDays(1);
            var ordersForDate = await FilterDashboardOrders(WorkOrderQuery(), lineId, areaId, groupId)
                .Where(x =>
                    (x.PlanDate >= selectedDate && x.PlanDate < nextDate) ||
                    (x.CreatedAt >= selectedDate && x.CreatedAt < nextDate) ||
                    (x.UpdatedAt >= selectedDate && x.UpdatedAt < nextDate) ||
                    (x.StartedAt.HasValue && x.StartedAt.Value >= selectedDate && x.StartedAt.Value < nextDate) ||
                    (x.CompletedAt.HasValue && x.CompletedAt.Value >= selectedDate && x.CompletedAt.Value < nextDate))
                .OrderBy(x => x.LineCode)
                .ThenBy(x => x.OrderNumber)
                .ToListAsync();
            var latestOrders = ordersForDate
                .OrderByDescending(x => x.UpdatedAt)
                .ThenByDescending(x => x.Id)
                .Take(50)
                .ToList();

            var completedOrders = ordersForDate
                .Where(x => x.CompletedAt.HasValue &&
                    x.CompletedAt.Value >= selectedDate &&
                    x.CompletedAt.Value < nextDate)
                .ToList();
            var actualQty = completedOrders.Sum(x => x.ActualQty);
            var shiftOutputs = startDate.HasValue || endDate.HasValue
                ? await GetDailyShiftOutputsForDates(Enumerable.Range(0, (lastDate - selectedDate).Days + 1).Select(day => selectedDate.AddDays(day)).ToList(), lineId, areaId, groupId)
                : await GetDailyShiftOutputsForDates(GetPreviousWorkDates(selectedDate, 5), lineId, areaId, groupId);

            return ApiOk(new ProductionDashboardSummary
            {
                TotalWorkOrders = ordersForDate.Count,
                WaitingWorkOrders = ordersForDate.Count(x => x.Status == ProductionWorkOrderStatus.WAITING),
                RunningWorkOrders = ordersForDate.Count(x => x.Status == ProductionWorkOrderStatus.IN_PROGRESS),
                RemainingWorkOrders = ordersForDate.Count(x => x.Status == ProductionWorkOrderStatus.REMAINING),
                CompletedWorkOrders = completedOrders.Count,
                RunningWeight = ordersForDate.Where(x => x.Status == ProductionWorkOrderStatus.IN_PROGRESS).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                WaitingWeight = ordersForDate.Where(x => x.Status == ProductionWorkOrderStatus.WAITING).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                RemainingWeight = ordersForDate.Where(x => x.Status == ProductionWorkOrderStatus.REMAINING).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                TotalWeight = completedOrders.Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                ActualQty = actualQty,
                RejectQty = completedOrders.Sum(x => x.RejectQty),
                WorkOrders = latestOrders.Select(ToDashboardResponse).ToList(),
                DailyShiftOutputs = shiftOutputs.Daily,
                LineShiftOutputs = shiftOutputs.ByLine,
                AreaShiftOutputs = shiftOutputs.ByArea,
                GroupShiftOutputs = shiftOutputs.ByGroup
            });
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("work-orders/{id:int}")]
    public async Task<IActionResult> DeleteScannedWorkOrder(int id)
    {
        try
        {
            var deleted = await _db.ProductionWorkOrders.Where(x => x.Id == id).ExecuteDeleteAsync();
            return deleted == 0 ? ApiNotFound("Work order tidak ditemukan.") : ApiOk(new { id }, "Work order berhasil dihapus.");
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [HttpGet("work-orders")]
    public async Task<IActionResult> WorkOrders([FromQuery] ProductionWorkOrderStatus? status, [FromQuery] DateTime? date)
    {
        var query = WorkOrderQuery();
        if (status.HasValue)
        {
            var statusMasterId = ProductionStatusMaster.ToId(status.Value);
            query = query.Where(x => x.StatusMasterId == statusMasterId);
        }

        if (date.HasValue)
        {
            var selectedDate = date.Value.Date;
            var nextDate = selectedDate.AddDays(1);
            query = query.Where(x => x.PlanDate >= selectedDate && x.PlanDate < nextDate);
        }

        var items = await query.OrderByDescending(x => x.UpdatedAt).ToListAsync();
        return ApiOk(items.Select(ToResponse).ToList());
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders")]
    public async Task<IActionResult> CreateWorkOrder([FromBody] CreateProductionWorkOrderRequest request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.OrderNumber))
            {
                throw new ArgumentException("Order number is required.");
            }

            if (string.IsNullOrWhiteSpace(request.LineCode))
            {
                throw new ArgumentException("Line is required.");
            }

            var requestLot = NormalizeText(request.LotNo);
            if (await _db.ProductionWorkOrders.AnyAsync(x => x.LineCode == request.LineCode.Trim() &&
                (x.OrderNumber == request.OrderNumber.Trim() || (requestLot != null && x.LotIdentity == requestLot))))
                throw new ArgumentException("Lot atau Order No sudah digunakan pada Line ini.");

            var order = new ProductionWorkOrder
            {
                OrderNumber = request.OrderNumber.Trim(),
                LineCode = request.LineCode.Trim(),
                LotIdentity = NormalizeText(request.LotNo),
                PlanDate = request.PlanDate?.Date ?? DateTime.Today,
                TargetQty = 0,
                Status = ProductionWorkOrderStatus.WAITING
            };
            _db.ProductionWorkOrders.Add(order);
            await _db.SaveChangesAsync();
            await UpsertReleaseProductionOrderDetail(order.Id, request.OrderNumber, request.LotNo, request.ProjectNo, request.Weight);
            await _db.SaveChangesAsync();
            await ReloadWorkOrder(order);
            return ApiCreated(ToResponse(order), "Work order created successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/scan")]
    public async Task<IActionResult> ScanWorkOrder([FromBody] ScanOrderNumberRequest request)
    {
        try
        {
            var rawScanCode = NormalizeText(request.LotNo) ?? NormalizeText(request.OrderNumber);
            var code = ExtractLotNoFromScan(rawScanCode);
            var lineNo = ExtractShiageLineNoFromScan(rawScanCode);
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new ArgumentException("Lot No is required.");
            }

            if (!request.AreaMasterId.HasValue || !request.GroupId.HasValue ||
                !await _db.ProductionGroups.AnyAsync(x => x.Id == request.GroupId && x.IsActive && x.AreaMasterId == request.AreaMasterId && x.AreaMaster != null && x.AreaMaster.IsActive))
                throw new ArgumentException("Pilih Area dan Group aktif yang sesuai sebelum scan Lot.");

            var candidateQuery = WorkOrderQuery().Where(x => x.OrderNumber == code || x.LotIdentity == code);
            if (lineNo is not null) candidateQuery = candidateQuery.Where(x => x.LineCode == lineNo);
            var candidates = await candidateQuery.Select(x => new { x.LineCode, x.LotIdentity }).Distinct().Take(2).ToListAsync();
            if (candidates.Count > 1)
                throw new ArgumentException("Lot atau Order No ditemukan pada lebih dari satu Line. Scan barcode dengan kode Line (contoh: L1 LOTNO).");

            var lookupLot = candidates.FirstOrDefault()?.LotIdentity ?? code;
            var shiageResult = await FetchShiageLotNo(lookupLot, lineNo);
            if (shiageResult is null) return ApiNotFound("Lot No / order number tidak ditemukan di Shiage.");
            var resultLine = NormalizeText(shiageResult.Line);
            if (resultLine is null) throw new ArgumentException("Field LINE dari Shiage kosong. Work order tidak disimpan.");
            resultLine = NormalizeLineCode(resultLine);
            if (lineNo is not null && !string.Equals(resultLine, lineNo, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Line dari Shiage tidak sesuai dengan barcode. Work order tidak disimpan.");

            var resultLot = NormalizeText(shiageResult.LotNo);
            if (resultLot is not null && !string.Equals(resultLot, lookupLot, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Lot dari Shiage tidak sesuai dengan hasil scan. Work order tidak disimpan.");
            var orderNumber = NormalizeText(shiageResult.OrderNo) ?? resultLot ?? lookupLot;
            var lotNo = resultLot ?? lookupLot;
            var matches = await WorkOrderQuery().Where(x => x.LineCode == resultLine && x.AreaMasterId == request.AreaMasterId && x.GroupId == request.GroupId && (x.LotIdentity == lotNo || x.OrderNumber == orderNumber)).Take(2).ToListAsync();
            if (matches.Count > 1 || (matches.Count == 1 && matches[0].LotIdentity is not null && !string.Equals(matches[0].LotIdentity, lotNo, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Lot atau Order No pada Line ini memiliki data yang bertentangan. Periksa data sebelum scan ulang.");
            var order = matches.SingleOrDefault();
            if (order is null)
            {
                // Reuse an unassigned legacy waiting order without losing its history.
                var legacy = await WorkOrderQuery().Where(x => x.LineCode == resultLine && x.AreaMasterId == null && x.GroupId == null && x.StatusMasterId == 1 && (x.LotIdentity == lotNo || (x.LotIdentity == null && x.OrderNumber == orderNumber))).Take(2).ToListAsync();
                if (legacy.Count > 1) throw new ArgumentException("Ditemukan lebih dari satu work order lama untuk Lot ini. Periksa data sebelum scan ulang.");
                order = legacy.SingleOrDefault();
                if (order is not null) { order.AreaMasterId = request.AreaMasterId; order.GroupId = request.GroupId; }
            }
            if (order is not null)
            {
                if (order.LotIdentity is null)
                {
                    // Old orders without a Lot No can be matched by their Order No, without changing their history.
                    order.LotIdentity = lotNo;
                    var detail = await _db.ReleaseProductionOrderDetails.FirstOrDefaultAsync(x => x.ProductionWorkOrderId == order.Id);
                    if (detail is null)
                        await UpsertReleaseProductionOrderDetail(order.Id, orderNumber, lotNo, shiageResult.ProjectNo, shiageResult.Weight, shiageResult.ProjectName);
                    else if (string.IsNullOrWhiteSpace(detail.LotNo))
                        detail.LotNo = lotNo;
                }
                AddLog(order.Id, ProductionActivityType.CUTTING_LIST_SCAN, $"Lot No scan {code}");
                await _db.SaveChangesAsync();
                return ApiOk(ToResponse(order), "Lot No found.");
            }

            await using var transaction = await _db.Database.BeginTransactionAsync();
            order = new ProductionWorkOrder
            {
                OrderNumber = orderNumber,
                LotIdentity = lotNo,
                LineCode = resultLine,
                AreaMasterId = request.AreaMasterId,
                GroupId = request.GroupId,
                PlanDate = shiageResult.CutPlan ?? DateTime.Today,
                TargetQty = 0,
                Status = ProductionWorkOrderStatus.WAITING
            };
            _db.ProductionWorkOrders.Add(order);
            await _db.SaveChangesAsync();
            await UpsertReleaseProductionOrderDetail(order.Id, orderNumber, lotNo, shiageResult.ProjectNo, shiageResult.Weight, shiageResult.ProjectName);
            var logCode = rawScanCode == code ? code : $"{rawScanCode} -> {code}";
            AddLog(order.Id, ProductionActivityType.CUTTING_LIST_SCAN, $"Lot No scan {logCode}");
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            await ReloadWorkOrder(order);
            return ApiCreated(ToResponse(order), "Lot No found from Shiage and registered.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/scan-pic")]
    public async Task<IActionResult> ScanPic(int id, [FromBody] ScanPicRequest request)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            var operatorCode = NormalizeText(request.CardUid);
            var pic = await FindActivePicCard(operatorCode);
            if (pic is null)
            {
                return ApiNotFound("PIC is not registered or the card is inactive.");
            }

            if (order.Status == ProductionWorkOrderStatus.FINISH)
            {
                throw new InvalidOperationException("Operators cannot be added to a finished work order.");
            }

            var activeOperator = order.Operators.FirstOrDefault(x => x.IsActive && x.PicCardId == pic.Id);
            if (activeOperator is null)
            {
                activeOperator = new ProductionWorkOrderOperator
                {
                    ProductionWorkOrderId = order.Id,
                    PicCardId = pic.Id,
                    IsActive = true,
                    ScannedAt = DateTime.Now
                };
                activeOperator.PicCard = pic;
                order.Operators.Add(activeOperator);
                _db.ProductionWorkOrderOperators.Add(activeOperator);
            }
            else
            {
                activeOperator.ScannedAt = DateTime.Now;
            }

            order.UpdatedAt = DateTime.Now;
            pic.LastScannedAt = DateTime.Now;
            AddLog(order.Id, ProductionActivityType.PIC_SCAN, $"Operator {pic.EmployeeNo} - {pic.FullName}");
            await _db.SaveChangesAsync();
            await ReloadWorkOrder(order);
            return ApiOk(ToResponse(order), "Operator added successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpGet("settings/shiage-lot-no")]
    public async Task<IActionResult> GetShiageLotNoSetting()
    {
        var setting = await GetIntegrationSettingEntity(ShiageLotNoSettingKey);
        return ApiOk(ToSettingResponse(setting));
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpPut("settings/shiage-lot-no")]
    public async Task<IActionResult> SaveShiageLotNoSetting([FromBody] SaveProductionIntegrationSettingRequest request)
    {
        return await SaveIntegrationSetting(ShiageLotNoSettingKey, request, "Setting endpoint Shiage berhasil disimpan.");
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpGet("settings/integration/{settingKey}")]
    public async Task<IActionResult> GetIntegrationSetting(string settingKey)
    {
        try
        {
            var normalizedSettingKey = NormalizeSettingKey(settingKey);
            var setting = await GetIntegrationSettingEntity(normalizedSettingKey);
            return ApiOk(ToSettingResponse(setting));
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpPut("settings/integration/{settingKey}")]
    public async Task<IActionResult> SaveIntegrationSetting(string settingKey, [FromBody] SaveProductionIntegrationSettingRequest request)
    {
        try
        {
            var normalizedSettingKey = NormalizeSettingKey(settingKey);
            return await SaveIntegrationSetting(normalizedSettingKey, request, "Setting endpoint berhasil disimpan.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpPost("settings/integration/internal-system-auth/test-login")]
    public async Task<IActionResult> TestInternalSystemLogin([FromBody] SaveProductionIntegrationSettingRequest request)
    {
        try
        {
            var storedSetting = await GetIntegrationSettingEntity(InternalSystemAuthSettingKey);
            var baseUrl = NormalizeBaseUrl(request.BaseUrl) ?? NormalizeBaseUrl(storedSetting.BaseUrl);
            var endpointPath = NormalizeEndpointPath(
                request.EndpointPath,
                storedSetting.EndpointPath is { Length: > 0 } ? storedSetting.EndpointPath : GetDefaultEndpointPath(InternalSystemAuthSettingKey));
            var username = NormalizeText(request.Username) ?? NormalizeText(storedSetting.Username);
            var password = NormalizeText(request.Password) ?? NormalizeText(storedSetting.Password);

            if (baseUrl is null)
            {
                throw new ArgumentException("Base URL is required.");
            }

            if (username is null)
            {
                throw new ArgumentException("Username is required.");
            }

            if (password is null)
            {
                throw new ArgumentException("Password is required.");
            }

            var url = $"{baseUrl}{endpointPath}";
            using var response = await _httpClientFactory.CreateClient().PostAsJsonAsync(url, new
            {
                email = username,
                password
            });
            var content = await response.Content.ReadAsStringAsync();
            var message = GetInternalLoginMessage(content) ?? response.ReasonPhrase ?? "Login request completed.";
            var token = GetInternalLoginToken(content);
            var refreshToken = GetInternalRefreshToken(content);
            var refresh = response.IsSuccessStatusCode && refreshToken is not null
                ? await TestInternalSystemRefresh(refreshToken, baseUrl)
                : null;

            if (response.IsSuccessStatusCode && token is not null)
            {
                CachedExternalToken = new ExternalAuthToken(
                    token,
                    refreshToken,
                    ResolveTokenExpiry(token),
                    $"{baseUrl}|{username}");
            }

            return ApiOk(new InternalSystemLoginTestResponse
            {
                Url = url,
                StatusCode = (int)response.StatusCode,
                Success = response.IsSuccessStatusCode,
                Message = message,
                TokenPreview = MaskToken(token),
                RefreshTokenPreview = MaskToken(refreshToken),
                Refresh = refresh,
                ResponsePreview = content.Length > 500 ? $"{content[..500]}..." : content
            }, response.IsSuccessStatusCode ? "Login external endpoint berhasil." : "Login external endpoint gagal.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpPost("settings/integration/shiage-lot-no/test")]
    public async Task<IActionResult> TestShiageLotNoEndpoint([FromBody] TestShiageEndpointRequest request)
    {
        try
        {
            var lotNo = ExtractLotNoFromScan(request.LotNo);
            var lineNo = ExtractShiageLineNoFromScan(request.LotNo);
            var setting = new ProductionIntegrationSetting
            {
                SettingKey = ShiageLotNoSettingKey,
                BaseUrl = NormalizeBaseUrl(request.BaseUrl) ?? string.Empty,
                EndpointPath = NormalizeEndpointPath(request.EndpointPath, GetDefaultEndpointPath(ShiageLotNoSettingKey)),
                FilterFieldName = NormalizeText(request.FilterFieldName) ?? GetDefaultFilterFieldName(ShiageLotNoSettingKey),
                Top = Math.Clamp(request.Top, 1, 1000),
                Skip = Math.Max(0, request.Skip),
                IsActive = request.IsActive
            };

            if (string.IsNullOrWhiteSpace(setting.BaseUrl))
            {
                throw new ArgumentException("Base URL is required.");
            }

            var url = BuildShiageUrl(setting, lotNo, lineNo);
            using var response = await SendShiageRequest(url);
            var content = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(BuildShiageErrorMessage(url, response, content));
            }

            using var document = JsonDocument.Parse(content);
            var rows = ResolveShiageDataRows(document.RootElement)
                .Select(ToFabShiageProductionResultResponse)
                .Take(10)
                .ToList();

            return ApiOk(rows, $"Endpoint berhasil diakses. {rows.Count} row diterima.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    private async Task<InternalSystemRefreshTestResult> TestInternalSystemRefresh(string refreshToken, string authBaseUrl)
    {
        var storedRefreshSetting = await GetIntegrationSettingEntity(InternalSystemRefreshSettingKey);
        if (!storedRefreshSetting.IsActive)
        {
            return new InternalSystemRefreshTestResult
            {
                Success = false,
                Message = "Refresh endpoint tidak aktif."
            };
        }

        var refreshBaseUrl = NormalizeBaseUrl(storedRefreshSetting.BaseUrl) ?? authBaseUrl;
        var refreshEndpointPath = NormalizeEndpointPath(
            storedRefreshSetting.EndpointPath,
            storedRefreshSetting.EndpointPath is { Length: > 0 }
                ? storedRefreshSetting.EndpointPath
                : GetDefaultEndpointPath(InternalSystemRefreshSettingKey));
        var separator = refreshEndpointPath.Contains('?') ? "&" : "?";
        var refreshUrl = $"{refreshBaseUrl}{refreshEndpointPath}{separator}refresh_token={Uri.EscapeDataString(refreshToken)}";

        using var response = await _httpClientFactory.CreateClient().PostAsync(refreshUrl, null);
        var content = await response.Content.ReadAsStringAsync();
        var message = GetInternalLoginMessage(content) ?? response.ReasonPhrase ?? "Refresh request completed.";
        var token = GetInternalLoginToken(content);

        return new InternalSystemRefreshTestResult
        {
            Url = refreshUrl,
            StatusCode = (int)response.StatusCode,
            Success = response.IsSuccessStatusCode,
            Message = message,
            TokenPreview = MaskToken(token),
            ResponsePreview = content.Length > 500 ? $"{content[..500]}..." : content
        };
    }

    private async Task<IActionResult> SaveIntegrationSetting(
        string settingKey,
        SaveProductionIntegrationSettingRequest request,
        string successMessage)
    {
        try
        {
            var baseUrl = NormalizeBaseUrl(request.BaseUrl);
            var endpointPath = NormalizeEndpointPath(request.EndpointPath, GetDefaultEndpointPath(settingKey));
            var filterFieldName = NormalizeText(request.FilterFieldName) ?? GetDefaultFilterFieldName(settingKey);

            if (baseUrl is null && settingKey != InternalSystemRefreshSettingKey)
            {
                throw new ArgumentException("Base URL is required.");
            }

            var setting = await _db.ProductionIntegrationSettings
                .FirstOrDefaultAsync(x => x.SettingKey == settingKey);
            var now = DateTime.Now;

            if (setting is null)
            {
                setting = new ProductionIntegrationSetting
                {
                    SettingKey = settingKey,
                    CreatedAt = now
                };
                _db.ProductionIntegrationSettings.Add(setting);
            }

            setting.BaseUrl = baseUrl ?? string.Empty;
            setting.EndpointPath = endpointPath;
            setting.Username = NormalizeText(request.Username);
            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                setting.Password = request.Password.Trim();
            }
            setting.FilterFieldName = filterFieldName;
            setting.Top = Math.Clamp(request.Top, 1, 1000);
            setting.Skip = Math.Max(0, request.Skip);
            setting.IsActive = request.IsActive;
            setting.UpdatedAt = now;

            await _db.SaveChangesAsync();
            ClearExternalTokenCache(settingKey);
            return ApiOk(ToSettingResponse(setting), successMessage);
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("fab-shiage-prod-res")]
    public async Task<IActionResult> FabShiageProductionResults([FromQuery] string? lotNo, [FromQuery] int top = 50, [FromQuery] int skip = 0)
    {
        top = Math.Clamp(top, 1, 1000);
        skip = Math.Max(skip, 0);

        var normalizedLotNo = NormalizeText(lotNo);
        var query = _db.ReleaseProductionOrderDetails.AsNoTracking()
            .Include(x => x.ProductionWorkOrder)
            .Include(x => x.ProjectMaster)
            .AsQueryable();

        if (normalizedLotNo is not null)
        {
            query = query.Where(x => x.LotNo == normalizedLotNo);
        }

        var rows = await query
            .OrderBy(x => x.LotNo)
            .Skip(skip)
            .Take(top)
            .Select(x => new FabShiageProductionResultResponse
            {
                ProjectNo = x.ProjectNo,
                ProjectName = x.ProjectMaster == null ? null : x.ProjectMaster.ProjectName,
                OrderNo = x.OrderNo ?? (x.ProductionWorkOrder == null ? null : x.ProductionWorkOrder.OrderNumber),
                LotNo = x.LotNo,
                Weight = x.Weight
            })
            .ToListAsync();

        return ApiOk(rows);
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/operators/{operatorId:long}/remove")]
    public async Task<IActionResult> RemoveOperator(int id, long operatorId)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status == ProductionWorkOrderStatus.FINISH)
            {
                throw new InvalidOperationException("Operators cannot be removed from a finished work order.");
            }

            var activeOperator = order.Operators.FirstOrDefault(x => x.Id == operatorId && x.IsActive);
            if (activeOperator is null)
            {
                return ApiNotFound("Active operator was not found on this work order.");
            }

            activeOperator.IsActive = false;
            activeOperator.RemovedAt = DateTime.Now;
            order.UpdatedAt = DateTime.Now;

            AddLog(order.Id, ProductionActivityType.OPERATOR_REMOVE, $"Operator {activeOperator.PicCard?.EmployeeNo} - {activeOperator.PicCard?.FullName} removed");
            await _db.SaveChangesAsync();
            await ReloadWorkOrder(order);
            return ApiOk(ToResponse(order), "Operator removed successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/start")]
    public async Task<IActionResult> Start(int id, [FromBody] StartWorkOrderRequest? request)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status == ProductionWorkOrderStatus.FINISH)
            {
                throw new InvalidOperationException("A finished work order cannot be started.");
            }

            if (order.Status == ProductionWorkOrderStatus.IN_PROGRESS)
            {
                throw new InvalidOperationException("Work order is already in progress.");
            }

            var groupId = request?.GroupId;
            if (!groupId.HasValue) throw new ArgumentException("Pilih group sebelum Start Order.");
            if (order.GroupId.HasValue && order.GroupId != groupId)
                throw new ArgumentException("Work order ini terdaftar pada group lain. Scan Lot untuk group yang dipilih.");
            if (order.AreaMasterId.HasValue && request?.AreaMasterId.HasValue == true && order.AreaMasterId != request.AreaMasterId)
                throw new ArgumentException("Work order ini terdaftar pada area lain. Scan Lot untuk area yang dipilih.");
            if (order.Status == ProductionWorkOrderStatus.REMAINING && order.GroupId.HasValue && order.GroupId != groupId)
                throw new InvalidOperationException("Resume this work order using its original group.");
            var activeOperators = await _db.ProductionActiveOperators
                .Include(x => x.PicCard)
                .Include(x => x.ShiftMaster)
                .Where(x => x.IsActive && x.GroupId == groupId)
                .OrderBy(x => x.ScannedAt)
                .ToListAsync();
            if (activeOperators.Count == 0)
            {
                throw new InvalidOperationException("Scan at least one active operator before starting the work order.");
            }

            var currentShift = await GetCurrentShift();
            var lineMasterId = request?.AreaMasterId ?? order.AreaMasterId;
            if (!lineMasterId.HasValue)
            {
                throw new InvalidOperationException("Pilih area sebelum Start Order Number.");
            }

            var line = await _db.AreaMasters.FirstOrDefaultAsync(x => x.Id == lineMasterId.Value && x.IsActive);
            if (line is null)
            {
                throw new InvalidOperationException("Area tidak ditemukan atau sudah tidak aktif.");
            }

            var group = await _db.ProductionGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == groupId && x.IsActive && x.AreaMasterId == line.Id);
            if (group is null) throw new InvalidOperationException("Group does not belong to the selected area or is inactive.");
            if (currentShift is null) throw new InvalidOperationException("No active shift is scheduled at this time.");
            var shiftDate = currentShift.StartSchedule > currentShift.FinishSchedule && DateTime.Now.TimeOfDay < currentShift.FinishSchedule ? DateTime.Today.AddDays(-1) : DateTime.Today;
            if (group.ActiveShiftKey != $"{currentShift.Id}:{shiftDate:yyyy-MM-dd}") throw new InvalidOperationException("Activate the group for the current shift before starting.");

            var resuming = order.Status == ProductionWorkOrderStatus.REMAINING;
            var startedAt = order.StartedAt ?? DateTime.Now;
            SyncActiveOperatorsToWorkOrder(order, activeOperators, currentShift);

            order.Status = ProductionWorkOrderStatus.IN_PROGRESS;
            order.StartedAt = startedAt;
            order.ShiftMasterId = currentShift?.Id;
            order.AreaMasterId = line.Id;
            order.GroupId = groupId;
            order.AreaMaster = line;
            order.UpdatedAt = DateTime.Now;
            if (!resuming)
            {
                await ReplaceOperatorSnapshots(
                    order.Id,
                    ProductionOperatorSnapshotType.START,
                    CreateSnapshotsFromActiveOperators(order.Id, ProductionOperatorSnapshotType.START, activeOperators, currentShift, startedAt));
            }
            AddLog(order.Id, resuming ? ProductionActivityType.WORK_RESUME : ProductionActivityType.WORK_START, $"Production work {(resuming ? "resumed" : "started")} at {line.AreaName}");
            await _db.SaveChangesAsync();
            await ReloadWorkOrder(order);
            return ApiOk(ToResponse(order), "Work order started.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/progress")]
    public async Task<IActionResult> UpdateProgress(int id, [FromBody] UpdateProductionRequest request)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status != ProductionWorkOrderStatus.IN_PROGRESS)
            {
                throw new InvalidOperationException("Output can only be updated while the work order is running.");
            }

            var actualQty = request.ActualQty.GetValueOrDefault(order.ActualQty);
            var rejectQty = request.RejectQty.GetValueOrDefault(0);

            if (actualQty < 0 || rejectQty < 0)
            {
                throw new ArgumentException("Quantity cannot be negative.");
            }

            order.ActualQty = actualQty;
            order.RejectQty = rejectQty;
            order.UpdatedAt = DateTime.Now;
            AddLog(order.Id, ProductionActivityType.PRODUCTION_UPDATE, request.Remarks ?? $"Actual {actualQty}, reject {rejectQty}");
            await _db.SaveChangesAsync();
            return ApiOk(ToResponse(order), "Production output updated.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/complete")]
    public async Task<IActionResult> Complete(int id, [FromBody] UpdateProductionRequest? request)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status != ProductionWorkOrderStatus.IN_PROGRESS)
            {
                throw new InvalidOperationException("Work order must be IN_PROGRESS before it can be completed.");
            }

            if (request is not null)
            {
                var actualQty = request.ActualQty.GetValueOrDefault(order.ActualQty);
                var rejectQty = request.RejectQty.GetValueOrDefault(0);
                if (actualQty < 0 || rejectQty < 0)
                {
                    throw new ArgumentException("Quantity cannot be negative.");
                }

                order.ActualQty = actualQty;
                order.RejectQty = rejectQty;
            }

            var completedAt = DateTime.Now;
            order.Status = ProductionWorkOrderStatus.FINISH;
            order.CompletedAt = completedAt;
            order.UpdatedAt = DateTime.Now;
            await SaveFinishOperatorSnapshots(order, completedAt);
            AddLog(order.Id, ProductionActivityType.WORK_COMPLETE, request?.Remarks ?? "Production work completed");
            await _db.SaveChangesAsync();
            return ApiOk(ToResponse(order), "Work order completed.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/finish")]
    public async Task<IActionResult> Finish(int id)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status != ProductionWorkOrderStatus.IN_PROGRESS)
            {
                throw new InvalidOperationException("Work order must be IN_PROGRESS before finish.");
            }

            var completedAt = DateTime.Now;
            order.Status = ProductionWorkOrderStatus.FINISH;
            order.CompletedAt = completedAt;
            order.UpdatedAt = DateTime.Now;
            await SaveFinishOperatorSnapshots(order, completedAt);
            AddLog(order.Id, ProductionActivityType.WORK_COMPLETE, "Production work finished");
            await _db.SaveChangesAsync();
            return ApiOk(ToResponse(order), "Work order finished.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/remaining")]
    public async Task<IActionResult> MarkRemaining(int id, [FromBody] UpdateProductionRequest? request)
    {
        try
        {
            var reason = request?.Remarks?.Trim();
            if (string.IsNullOrWhiteSpace(reason)) throw new InvalidOperationException("Reason is required.");
            var order = await FindWorkOrder(id);
            if (order is null) return ApiNotFound("Work order was not found.");
            if (order.Status != ProductionWorkOrderStatus.IN_PROGRESS)
                throw new InvalidOperationException("Only an in-progress work order can be marked as remaining.");
            order.Status = ProductionWorkOrderStatus.REMAINING;
            order.UpdatedAt = DateTime.Now;
            AddLog(order.Id, ProductionActivityType.WORK_REMAINING, reason);
            await _db.SaveChangesAsync();
            return ApiOk(ToResponse(order), "Work order marked as remaining.");
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("work-orders/{id:int}/cancel-finish")]
    public async Task<IActionResult> CancelFinish(int id, [FromBody] UpdateProductionRequest? request)
    {
        try
        {
            var order = await FindWorkOrder(id);
            if (order is null)
            {
                return ApiNotFound("Work order was not found.");
            }

            if (order.Status != ProductionWorkOrderStatus.FINISH || !order.CompletedAt.HasValue)
            {
                throw new InvalidOperationException("Work order is not finished or can no longer be canceled.");
            }

            order.Status = ProductionWorkOrderStatus.IN_PROGRESS;
            order.CompletedAt = null;
            order.UpdatedAt = DateTime.Now;
            await ClearOperatorSnapshots(order.Id, ProductionOperatorSnapshotType.FINISH);
            AddLog(order.Id, ProductionActivityType.FINISH_CANCELLED, request?.Remarks ?? "Production finish cancelled");
            await _db.SaveChangesAsync();
            return ApiOk(ToResponse(order), "Finish canceled.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("cutting-lists")]
    public async Task<IActionResult> CuttingLists([FromQuery] DateTime? date, [FromQuery] string? search)
    {
        return ApiOk(await GetProductionHistoryRows(null, date, null, null, null, search));
    }

    [HttpGet("cutting-lists/export")]
    public async Task<IActionResult> ExportCuttingLists(
        [FromQuery] CuttingListStatus? status,
        [FromQuery] DateTime? date,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] string? search)
    {
        var rows = await GetProductionHistoryRows(status, date, startDate, endDate, null, search);
        var exporter = new ProductionHistoryExcelExporter();
        var fileContent = exporter.Export(rows, new ProductionHistoryExportContext(DateTime.Now, "Production History"));
        var fileName = $"Production-History-{DateTime.Now:yyyyMMdd-HHmm}.xlsx";

        return File(
            fileContent,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    [HttpGet("cutting-lists/{id:int}/export")]
    public async Task<IActionResult> ExportCuttingListDetail(int id)
    {
        var rows = await GetProductionHistoryRows(null, null, null, null, id);
        if (rows.Count == 0)
        {
            return ApiNotFound("Production history was not found.");
        }

        var row = rows[0];
        var exporter = new ProductionHistoryExcelExporter();
        var fileContent = exporter.ExportDetail(row, new ProductionHistoryExportContext(DateTime.Now, "Production History Detail"));
        var fileName = $"Production-History-{SanitizeFileName(row.LotNo ?? row.OrderNumber ?? row.Id.ToString())}-{DateTime.Now:yyyyMMdd-HHmm}.xlsx";

        return File(
            fileContent,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    private async Task<List<CuttingListResponse>> GetProductionHistoryRows(
        CuttingListStatus? status,
        DateTime? date,
        DateTime? startDate,
        DateTime? endDate,
        int? cuttingListId,
        string? search = null)
    {
        var query = WorkOrderWithSnapshotsQuery();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.OrderNumber.Contains(term) ||
                (x.ReleaseProductionOrderDetail != null &&
                 ((x.ReleaseProductionOrderDetail.LotNo != null && x.ReleaseProductionOrderDetail.LotNo.Contains(term)) ||
                  (x.ReleaseProductionOrderDetail.ProjectNo != null && x.ReleaseProductionOrderDetail.ProjectNo.Contains(term)))));
        }
        if (cuttingListId.HasValue)
        {
            query = query.Where(x => x.Id == cuttingListId.Value);
        }

        if (date.HasValue)
        {
            var selectedDate = date.Value.Date;
            var nextDate = selectedDate.AddDays(1);
            query = query.Where(x => x.CreatedAt >= selectedDate && x.CreatedAt < nextDate);
        }
        else
        {
            if (startDate.HasValue)
            {
                query = query.Where(x => x.CreatedAt >= startDate.Value.Date);
            }

            if (endDate.HasValue)
            {
                query = query.Where(x => x.CreatedAt < endDate.Value.Date.AddDays(1));
            }
        }

        if (status.HasValue)
        {
            var statusMasterId = ProductionStatusMaster.ToId(status.Value);
            query = query.Where(x => x.StatusMasterId == statusMasterId);
        }

        var workOrders = await query
            .OrderByDescending(x => x.PlanDate)
            .ThenBy(x => x.LineCode)
            .ToListAsync();

        return workOrders
            .Select(ToProductionHistoryResponse)
            .ToList();
    }

    private static string SanitizeFileName(string value)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalidChars.Contains(ch) ? '-' : ch).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "Detail" : sanitized;
    }

    [RequirePageAccess("production_history")]
    [HttpPost("cutting-lists")]
    public async Task<IActionResult> CreateCuttingList([FromBody] CreateCuttingListRequest request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.LineCode))
            {
                throw new ArgumentException("Line is required.");
            }

            var orderNumber = NormalizeText(request.LotNo) ?? $"WO-{DateTime.Now:yyyyMMddHHmmssfff}";
            var requestLot = NormalizeText(request.LotNo);
            if (await _db.ProductionWorkOrders.AnyAsync(x => x.LineCode == request.LineCode.Trim() &&
                (x.OrderNumber == orderNumber || (requestLot != null && x.LotIdentity == requestLot))))
                throw new ArgumentException("Lot atau Order No sudah digunakan pada Line ini.");

            var item = new ProductionWorkOrder
            {
                OrderNumber = orderNumber,
                LineCode = request.LineCode.Trim(),
                LotIdentity = NormalizeText(request.LotNo),
                PlanDate = request.PlanDate.Date,
                TargetQty = Math.Max(0, request.PlannedQty),
                Status = ProductionWorkOrderStatus.WAITING
            };
            _db.ProductionWorkOrders.Add(item);
            await _db.SaveChangesAsync();
            await UpsertReleaseProductionOrderDetail(item.Id, orderNumber, request.LotNo, request.ProjectNo, request.Weight);
            await _db.SaveChangesAsync();
            await ReloadWorkOrder(item);
            return ApiCreated(ToProductionHistoryResponse(item), "Production work order created successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("pic-cards/{id:int}")]
    public async Task<IActionResult> DeletePicCard(int id)
    {
        var item = await _db.PicCards.FindAsync(id);
        if (item is null) return ApiNotFound("Operator tidak ditemukan.");
        if (await _db.ProductionGroupMembers.AnyAsync(x => x.PicCardId == id) ||
            await _db.ProductionActiveOperators.AnyAsync(x => x.PicCardId == id) ||
            await _db.ProductionWorkOrderOperators.AnyAsync(x => x.PicCardId == id) ||
            await _db.ProductionWorkOrderOperatorSnapshots.AnyAsync(x => x.PicCardId == id))
            return ApiBadRequest(new ArgumentException("Operator tidak dapat dihapus karena masih terhubung ke grup atau riwayat produksi. Nonaktifkan operator jika diperlukan."));
        try { _db.PicCards.Remove(item); await _db.SaveChangesAsync(); return ApiOk(new { id }, "Operator berhasil dihapus."); }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Operator masih digunakan dan tidak dapat dihapus.")); }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("shift-masters/{id:int}")]
    public async Task<IActionResult> DeleteShift(int id)
    {
        var item = await _db.ShiftMasters.FindAsync(id);
        if (item is null) return ApiNotFound("Shift tidak ditemukan.");
        if (await _db.ProductionWorkOrders.AnyAsync(x => x.ShiftMasterId == id) ||
            await _db.ProductionActiveOperators.AnyAsync(x => x.ShiftMasterId == id) ||
            await _db.ProductionWorkOrderOperators.AnyAsync(x => x.ShiftMasterId == id) ||
            await _db.ProductionWorkOrderOperatorSnapshots.AnyAsync(x => x.ShiftMasterId == id))
            return ApiBadRequest(new ArgumentException("Shift tidak dapat dihapus karena sudah digunakan dalam produksi atau riwayat operator."));
        try { _db.ShiftMasters.Remove(item); await _db.SaveChangesAsync(); return ApiOk(new { id }, "Shift berhasil dihapus."); }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Shift masih digunakan dan tidak dapat dihapus.")); }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("production-lines/{id:int}")]
    public async Task<IActionResult> DeleteProductionLine(int id)
    {
        var item = await _db.ProductionLines.FindAsync(id);
        if (item is null) return ApiNotFound("Line tidak ditemukan.");
        if (await _db.AreaMasters.AnyAsync(x => x.ParentLineId == id))
            return ApiBadRequest(new ArgumentException("Line tidak dapat dihapus karena masih memiliki Area."));
        try { _db.ProductionLines.Remove(item); await _db.SaveChangesAsync(); return ApiOk(new { id }, "Line berhasil dihapus."); }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Line masih digunakan dan tidak dapat dihapus.")); }
    }

    [RequirePageAccess(adminOnly: true)]
    [HttpDelete("line-master/{id:int}")]
    public async Task<IActionResult> DeleteArea(int id)
    {
        var item = await _db.AreaMasters.FindAsync(id);
        if (item is null) return ApiNotFound("Area tidak ditemukan.");
        if (await _db.ProductionGroups.AnyAsync(x => x.AreaMasterId == id) ||
            await _db.ProductionWorkOrders.AnyAsync(x => x.AreaMasterId == id))
            return ApiBadRequest(new ArgumentException("Area tidak dapat dihapus karena masih memiliki Group atau digunakan pada work order."));
        try { _db.AreaMasters.Remove(item); await _db.SaveChangesAsync(); return ApiOk(new { id }, "Area berhasil dihapus."); }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Area masih digunakan dan tidak dapat dihapus.")); }
    }

    [HttpGet("pic-cards")]
    public async Task<IActionResult> PicCards()
    {
        return ApiOk(await _db.PicCards.AsNoTracking().OrderBy(x => x.FullName).ToListAsync());
    }

    [RequirePageAccess("operator_list")]
    [HttpPost("pic-cards")]
    public async Task<IActionResult> RegisterPicCard([FromBody] RegisterPicCardRequest request)
    {
        try
        {
            var cardUid = request.CardUid.Trim();
            var employeeNo = request.EmployeeNo.Trim();
            var fullName = request.FullName.Trim();

            if (string.IsNullOrWhiteSpace(cardUid))
            {
                throw new ArgumentException("Scan ID is required.");
            }

            if (string.IsNullOrWhiteSpace(employeeNo))
            {
                throw new ArgumentException("NIK is required.");
            }

            if (string.IsNullOrWhiteSpace(fullName))
            {
                throw new ArgumentException("Nama is required.");
            }

            var existingOperator = await _db.PicCards.AsNoTracking().FirstOrDefaultAsync(x => x.EmployeeNo == employeeNo);
            if (existingOperator is not null)
            {
                throw new ArgumentException($"Nama {existingOperator.FullName} dengan NIK {existingOperator.EmployeeNo} sudah diinput.");
            }

            if (await _db.PicCards.AnyAsync(x => x.CardUid == cardUid))
            {
                throw new ArgumentException("Scan ID sudah terdaftar.");
            }

            var item = new PicCard
            {
                CardUid = cardUid,
                EmployeeNo = employeeNo,
                FullName = fullName,
                Department = "Production",
                Shift = "General",
                IsActive = true,
                CreatedAt = DateTime.Now
            };

            _db.PicCards.Add(item);
            await _db.SaveChangesAsync();
            return ApiCreated(item, "Operator card registered successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("operator_list")]
    [HttpPut("pic-cards/{id:int}")]
    public async Task<IActionResult> UpdatePicCard(int id, [FromBody] UpdatePicCardRequest request)
    {
        try
        {
            var item = await _db.PicCards.FindAsync(id);
            if (item is null) return ApiNotFound("Operator card was not found.");
            var cardUid = request.CardUid?.Trim() ?? "";
            var employeeNo = request.EmployeeNo?.Trim() ?? "";
            var fullName = request.FullName?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(cardUid) || string.IsNullOrWhiteSpace(employeeNo) || string.IsNullOrWhiteSpace(fullName))
                throw new ArgumentException("Scan ID, NIK, dan Nama wajib diisi.");
            if (cardUid.Length > 80 || employeeNo.Length > 50 || fullName.Length > 150)
                throw new ArgumentException("Scan ID, NIK, atau Nama terlalu panjang.");
            if (await _db.PicCards.AnyAsync(x => x.Id != id && x.CardUid == cardUid))
                throw new ArgumentException("Scan ID is already registered.");
            if (await _db.PicCards.AnyAsync(x => x.Id != id && x.EmployeeNo == employeeNo))
                throw new ArgumentException("NIK is already registered.");
            item.CardUid = cardUid;
            item.EmployeeNo = employeeNo;
            item.FullName = fullName;
            item.IsActive = request.IsActive;
            if (!request.IsActive)
            {
                var now = DateTime.Now;
                var activeOperators = await _db.ProductionActiveOperators.Where(x => x.PicCardId == id && x.IsActive).ToListAsync();
                foreach (var activeOperator in activeOperators)
                {
                    activeOperator.IsActive = false;
                    activeOperator.RemovedAt = now;
                    activeOperator.UpdatedAt = now;
                }
            }
            await _db.SaveChangesAsync();
            return ApiOk(item, "Operator updated successfully.");
        }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Scan ID atau NIK sudah terdaftar.")); }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [RequirePageAccess("operator_list")]
    [HttpPost("pic-cards/{id:int}/deactivate")]
    public async Task<IActionResult> DeactivatePicCard(int id)
    {
        try
        {
            var item = await _db.PicCards.FindAsync(id);
            if (item is null)
            {
                return ApiNotFound("Operator card was not found.");
            }

            var now = DateTime.Now;
            item.IsActive = false;

            var activeOperators = await _db.ProductionActiveOperators
                .Where(x => x.PicCardId == id && x.IsActive)
                .ToListAsync();
            foreach (var activeOperator in activeOperators)
            {
                activeOperator.IsActive = false;
                activeOperator.RemovedAt = now;
                activeOperator.UpdatedAt = now;
            }

            await _db.SaveChangesAsync();
            return ApiOk(item, "Operator card deactivated successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("groups/{groupId:int}/activate")]
    public async Task<IActionResult> ActivateGroup(int groupId)
    {
        try
        {
            var now = DateTime.Now;
            var shift = await GetCurrentShift(now);
            if (shift is null) throw new ArgumentException("Tidak ada shift aktif saat ini.");
            var shiftDate = shift.StartSchedule > shift.FinishSchedule && now.TimeOfDay < shift.FinishSchedule ? now.Date.AddDays(-1) : now.Date;
            var shiftKey = $"{shift.Id}:{shiftDate:yyyy-MM-dd}";
            await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            var group = await _db.ProductionGroups.FromSqlInterpolated($"SELECT * FROM production_groups WHERE id = {groupId} FOR UPDATE")
                .FirstOrDefaultAsync();
            if (group is null || !group.IsActive) throw new ArgumentException("Group tidak aktif atau tidak ditemukan.");
            if (group.ActiveShiftKey != shiftKey)
            {
                var current = await _db.ProductionActiveOperators.Where(x => x.GroupId == groupId && x.IsActive).ToListAsync();
                foreach (var item in current) { item.IsActive = false; item.RemovedAt = now; item.UpdatedAt = now; }
                var memberIds = await _db.ProductionGroupMembers.Where(x => x.GroupId == groupId && x.PicCard != null && x.PicCard.IsActive).Select(x => x.PicCardId).ToListAsync();
                foreach (var memberId in memberIds.OrderBy(x => x))
                    await _db.PicCards.FromSqlInterpolated($"SELECT * FROM operator_master WHERE Id = {memberId} FOR UPDATE").AsNoTracking().ToListAsync();
                var conflicts = await (from active in _db.ProductionActiveOperators.AsNoTracking()
                    join other in _db.ProductionGroups.AsNoTracking() on active.GroupId equals other.Id
                    join pic in _db.PicCards.AsNoTracking() on active.PicCardId equals pic.Id
                    where active.IsActive && other.Id != groupId && memberIds.Contains(active.PicCardId) && other.ActiveShiftKey == shiftKey
                    select new { pic.FullName, other.GroupCode }).Distinct().ToListAsync();
                if (conflicts.Count > 0)
                {
                    var names = string.Join(", ", conflicts.Select(x => $"{x.FullName} ({x.GroupCode})"));
                    throw new ArgumentException($"Group tidak dapat diaktifkan. Operator berikut masih aktif di group lain: {names}. Keluarkan operator dari group tersebut terlebih dahulu.");
                }
                var running = await _db.ProductionWorkOrders.Include(x => x.Operators).ThenInclude(x => x.PicCard).Where(x => x.GroupId == groupId && x.StatusMasterId == 2).ToListAsync();
                var memberNames = await _db.PicCards.Where(x => memberIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.EmployeeNo + " - " + x.FullName);
                foreach (var order in running)
                {
                    foreach (var oldOperator in order.Operators.Where(x => x.IsActive))
                    {
                        oldOperator.IsActive = false; oldOperator.RemovedAt = now;
                        AddLog(order.Id, ProductionActivityType.OPERATOR_REMOVE, $"Operator {oldOperator.PicCard?.EmployeeNo} - {oldOperator.PicCard?.FullName} left group {group.GroupCode} at shift change");
                    }
                }
                foreach (var memberId in memberIds)
                {
                    var entry = new ProductionActiveOperator { GroupId = groupId, PicCardId = memberId, ShiftMasterId = shift.Id, IsActive = true, ScannedAt = now, CreatedAt = now, UpdatedAt = now };
                    _db.ProductionActiveOperators.Add(entry);
                    foreach (var order in running)
                    {
                        order.Operators.Add(new ProductionWorkOrderOperator { PicCardId = memberId, ProductionActiveOperator = entry, ShiftMasterId = shift.Id, IsActive = true, ScannedAt = now });
                        AddLog(order.Id, ProductionActivityType.PIC_SCAN, $"Operator {memberNames[memberId]} joined group {group.GroupCode} at shift change");
                    }
                }
                group.ActiveShiftKey = shiftKey;
                await _db.SaveChangesAsync();
            }
            else
            {
                // Members assigned after the group was first activated should join the current shift.
                // A member with a scan record in this shift was already handled, including manual removals.
                var memberIds = await _db.ProductionGroupMembers
                    .Where(x => x.GroupId == groupId && x.PicCard != null && x.PicCard.IsActive)
                    .Select(x => x.PicCardId).ToListAsync();
                var shiftStart = shiftDate.Add(shift.StartSchedule!.Value);
                var handledIds = await _db.ProductionActiveOperators
                    .Where(x => x.GroupId == groupId && x.ShiftMasterId == shift.Id && x.ScannedAt >= shiftStart && memberIds.Contains(x.PicCardId))
                    .Select(x => x.PicCardId).Distinct().ToListAsync();
                var newMemberIds = memberIds.Except(handledIds).OrderBy(x => x).ToList();
                foreach (var memberId in newMemberIds)
                    await _db.PicCards.FromSqlInterpolated($"SELECT * FROM operator_master WHERE Id = {memberId} FOR UPDATE").AsNoTracking().ToListAsync();
                if (newMemberIds.Count > 0)
                {
                    var conflicts = await (from active in _db.ProductionActiveOperators.AsNoTracking()
                        join other in _db.ProductionGroups.AsNoTracking() on active.GroupId equals other.Id
                        join pic in _db.PicCards.AsNoTracking() on active.PicCardId equals pic.Id
                        where active.IsActive && other.Id != groupId && newMemberIds.Contains(active.PicCardId) && other.ActiveShiftKey == shiftKey
                        select new { pic.FullName, other.GroupCode }).Distinct().ToListAsync();
                    if (conflicts.Count > 0)
                    {
                        var names = string.Join(", ", conflicts.Select(x => $"{x.FullName} ({x.GroupCode})"));
                        throw new ArgumentException($"Group tidak dapat diaktifkan. Operator berikut masih aktif di group lain: {names}. Keluarkan operator dari group tersebut terlebih dahulu.");
                    }
                    var running = await _db.ProductionWorkOrders.Include(x => x.Operators)
                        .Where(x => x.GroupId == groupId && x.StatusMasterId == 2).ToListAsync();
                    var memberNames = await _db.PicCards.Where(x => newMemberIds.Contains(x.Id))
                        .ToDictionaryAsync(x => x.Id, x => x.EmployeeNo + " - " + x.FullName);
                    foreach (var memberId in newMemberIds)
                    {
                        var entry = new ProductionActiveOperator { GroupId = groupId, PicCardId = memberId, ShiftMasterId = shift.Id, IsActive = true, ScannedAt = now, CreatedAt = now, UpdatedAt = now };
                        _db.ProductionActiveOperators.Add(entry);
                        foreach (var order in running)
                        {
                            if (order.Operators.Any(x => x.PicCardId == memberId && x.IsActive)) continue;
                            order.Operators.Add(new ProductionWorkOrderOperator { PicCardId = memberId, ProductionActiveOperator = entry, ShiftMasterId = shift.Id, IsActive = true, ScannedAt = now });
                            AddLog(order.Id, ProductionActivityType.PIC_SCAN, $"Operator {memberNames[memberId]} joined group {group.GroupCode}");
                        }
                    }
                    await _db.SaveChangesAsync();
                }
            }
            await transaction.CommitAsync();
            var operators = await ActiveOperatorQuery().Where(x => x.GroupId == groupId).ToListAsync();
            return ApiOk(ToActiveOperatorSummary(operators, shift));
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [HttpGet("active-operators")]
    public async Task<IActionResult> ActiveOperators([FromQuery] int? groupId)
    {
        var currentShift = await GetCurrentShift();
        var activeOperators = await ActiveOperatorQuery().Where(x => x.GroupId == groupId).ToListAsync();
        return ApiOk(ToActiveOperatorSummary(activeOperators, currentShift));
    }

    [RequirePageAccess("production_control")]
    [HttpPost("active-operators/preview")]
    public async Task<IActionResult> PreviewActiveOperator([FromBody] ScanPicRequest request)
    {
        try
        {
            if (!request.GroupId.HasValue) throw new ArgumentException("Select an active group first.");
            var group = await _db.ProductionGroups.AsNoTracking().Include(x => x.AreaMaster)
                .FirstOrDefaultAsync(x => x.Id == request.GroupId && x.IsActive && x.AreaMaster != null && x.AreaMaster.IsActive);
            if (group is null) return ApiNotFound("Active group was not found.");
            var pic = await FindActivePicCard(request.CardUid);
            if (pic is null) return ApiNotFound("Operator is not registered or the card is inactive.");
            if (await _db.ProductionActiveOperators.AnyAsync(x => x.GroupId == group.Id && x.PicCardId == pic.Id && x.IsActive))
                throw new ArgumentException("Operator sudah aktif di group ini.");
            var now = DateTime.Now;
            var shift = await GetCurrentShift(now);
            if (shift is null) throw new ArgumentException("Tidak ada shift aktif saat ini.");
            var shiftDate = shift.StartSchedule > shift.FinishSchedule && now.TimeOfDay < shift.FinishSchedule ? now.Date.AddDays(-1) : now.Date;
            var otherGroup = await FindOtherActiveOperatorGroup(pic.Id, group.Id, $"{shift.Id}:{shiftDate:yyyy-MM-dd}");
            if (otherGroup is not null)
                throw new ArgumentException($"{pic.FullName} masih aktif di group {otherGroup.GroupCode}, area {otherGroup.AreaName}. Lakukan check-out dari group tersebut, lalu tekan Check kembali.");
            var orders = await _db.ProductionWorkOrders.AsNoTracking().Include(x => x.ReleaseProductionOrderDetail)
                .Where(x => x.GroupId == group.Id && x.StatusMasterId == 2)
                .OrderBy(x => x.OrderNumber)
                .Select(x => new { id = x.Id, order_number = x.OrderNumber, lot_no = x.ReleaseProductionOrderDetail != null ? x.ReleaseProductionOrderDetail.LotNo : null })
                .ToListAsync();
            return ApiOk(new { group_id = group.Id, group_code = group.GroupCode, area_name = group.AreaMaster!.AreaName,
                operator_id = pic.Id, employee_no = pic.EmployeeNo, full_name = pic.FullName, department = pic.Department, work_orders = orders });
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("active-operators/scan")]
    public async Task<IActionResult> ScanActiveOperator([FromBody] ScanPicRequest request)
    {
        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            if (!request.GroupId.HasValue || !await _db.ProductionGroups.AnyAsync(x => x.Id == request.GroupId && x.IsActive))
                throw new ArgumentException("Select an active group first.");
            var operatorCode = NormalizeText(request.CardUid);
            if (operatorCode is null)
            {
                throw new ArgumentException("Operator card UID is required.");
            }

            var pic = await FindActivePicCard(operatorCode);
            if (pic is null)
            {
                return ApiNotFound("PIC is not registered or the card is inactive.");
            }

            await _db.PicCards.FromSqlInterpolated($"SELECT * FROM operator_master WHERE Id = {pic.Id} FOR UPDATE").AsNoTracking().ToListAsync();

            var now = DateTime.Now;
            var currentShift = await GetCurrentShift(now);
            if (currentShift is null) throw new ArgumentException("Tidak ada shift aktif saat ini.");
            var currentShiftDate = currentShift.StartSchedule > currentShift.FinishSchedule && now.TimeOfDay < currentShift.FinishSchedule ? now.Date.AddDays(-1) : now.Date;
            var currentShiftKey = $"{currentShift.Id}:{currentShiftDate:yyyy-MM-dd}";
            if (!await _db.ProductionGroups.AnyAsync(x => x.Id == request.GroupId && x.ActiveShiftKey == currentShiftKey))
                throw new ArgumentException("Aktifkan group untuk shift saat ini sebelum menambahkan operator.");
            var otherGroup = await FindOtherActiveOperatorGroup(pic.Id, request.GroupId.Value, currentShiftKey);
            if (otherGroup is not null)
                throw new ArgumentException($"{pic.FullName} masih aktif di group {otherGroup.GroupCode}, area {otherGroup.AreaName}. Lakukan check-out dari group tersebut, lalu tekan Check kembali.");
            var activeOperator = await _db.ProductionActiveOperators
                .FirstOrDefaultAsync(x => x.PicCardId == pic.Id && x.IsActive && x.GroupId == request.GroupId);
            if (request.RequireNew && activeOperator is not null)
                throw new ArgumentException("Operator sudah aktif di group ini.");

            if (activeOperator is null)
            {
                activeOperator = new ProductionActiveOperator
                {
                    PicCardId = pic.Id,
                    GroupId = request.GroupId,
                    ShiftMasterId = currentShift?.Id,
                    IsActive = true,
                    ScannedAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _db.ProductionActiveOperators.Add(activeOperator);
            }
            else
            {
                activeOperator.ShiftMasterId = currentShift?.Id;
                activeOperator.ScannedAt = now;
                activeOperator.UpdatedAt = now;
                activeOperator.RemovedAt = null;
            }

            pic.LastScannedAt = now;
            await _db.SaveChangesAsync();

            var groupCode = await _db.ProductionGroups.Where(x => x.Id == request.GroupId).Select(x => x.GroupCode).FirstAsync();
            var runningOrders = await _db.ProductionWorkOrders.Include(x => x.Operators).Where(x => x.GroupId == request.GroupId && x.StatusMasterId == 2).ToListAsync();
            if (request.ExpectedWorkOrderIds is not null && !runningOrders.Select(x => x.Id).OrderBy(x => x).SequenceEqual(request.ExpectedWorkOrderIds.Distinct().OrderBy(x => x)))
                throw new ArgumentException("Daftar WO berubah. Periksa kembali sebelum konfirmasi.");
            foreach (var runningOrder in runningOrders)
            {
                if (runningOrder.Operators.Any(x => x.PicCardId == pic.Id && x.IsActive)) continue;
                runningOrder.Operators.Add(new ProductionWorkOrderOperator { PicCardId = pic.Id, ProductionActiveOperatorId = activeOperator.Id, ShiftMasterId = currentShift?.Id, IsActive = true, ScannedAt = now });
                AddLog(runningOrder.Id, ProductionActivityType.PIC_SCAN, $"Operator {pic.EmployeeNo} - {pic.FullName} joined group {groupCode}");
            }
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();

            var activeOperators = await ActiveOperatorQuery().Where(x => x.GroupId == request.GroupId).ToListAsync();
            return ApiOk(ToActiveOperatorSummary(activeOperators, currentShift), "Operator is active.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    private sealed record ActiveOperatorGroup(string GroupCode, string AreaName);

    private Task<ActiveOperatorGroup?> FindOtherActiveOperatorGroup(int picId, int groupId, string shiftKey) =>
        (from active in _db.ProductionActiveOperators.AsNoTracking()
         join g in _db.ProductionGroups.AsNoTracking() on active.GroupId equals g.Id
         join area in _db.AreaMasters.AsNoTracking() on g.AreaMasterId equals area.Id
         where active.PicCardId == picId && active.IsActive && g.Id != groupId && g.ActiveShiftKey == shiftKey
         select new ActiveOperatorGroup(g.GroupCode, area.AreaName)).FirstOrDefaultAsync();

    [RequirePageAccess("production_control")]
    [HttpPost("active-operators/{id:long}/remove")]
    public async Task<IActionResult> RemoveActiveOperator(long id)
    {
        try
        {
            var activeOperator = await _db.ProductionActiveOperators.Include(x => x.PicCard)
                .FirstOrDefaultAsync(x => x.Id == id && x.IsActive);
            if (activeOperator is null)
            {
                return ApiNotFound("Active operator was not found.");
            }

            activeOperator.IsActive = false;
            activeOperator.RemovedAt = DateTime.Now;
            activeOperator.UpdatedAt = DateTime.Now;
            var activeOrderOperators = await _db.ProductionWorkOrderOperators.Include(x => x.ProductionWorkOrder).Where(x => x.ProductionWorkOrder != null && x.ProductionWorkOrder.GroupId == activeOperator.GroupId && x.ProductionWorkOrder.StatusMasterId == 2 && x.PicCardId == activeOperator.PicCardId && x.IsActive).ToListAsync();
            var groupCode = await _db.ProductionGroups.Where(x => x.Id == activeOperator.GroupId).Select(x => x.GroupCode).FirstOrDefaultAsync();
            foreach (var item in activeOrderOperators) { item.IsActive = false; item.RemovedAt = activeOperator.RemovedAt; AddLog(item.ProductionWorkOrderId, ProductionActivityType.OPERATOR_REMOVE, $"Operator {activeOperator.PicCard?.EmployeeNo} - {activeOperator.PicCard?.FullName} left group {groupCode ?? "-"}"); }
            await _db.SaveChangesAsync();

            var currentShift = await GetCurrentShift();
            var activeOperators = await ActiveOperatorQuery().Where(x => x.GroupId == activeOperator.GroupId).ToListAsync();
            return ApiOk(ToActiveOperatorSummary(activeOperators, currentShift), "Operator removed from active list.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("production_control")]
    [HttpPost("active-operators/remove-all")]
    public async Task<IActionResult> RemoveAllActiveOperators([FromQuery] int? groupId)
    {
        try
        {
            if (!groupId.HasValue) throw new ArgumentException("Select a group first.");
            var now = DateTime.Now;
            var activeOperators = await _db.ProductionActiveOperators
                .Where(x => x.IsActive && x.GroupId == groupId)
                .ToListAsync();

            foreach (var activeOperator in activeOperators)
            {
                activeOperator.IsActive = false;
                activeOperator.RemovedAt = now;
                activeOperator.UpdatedAt = now;
            }

            var activeOrderOperators = await _db.ProductionWorkOrderOperators.Include(x => x.ProductionWorkOrder).Include(x => x.PicCard).Where(x => x.ProductionWorkOrder != null && x.ProductionWorkOrder.GroupId == groupId && x.ProductionWorkOrder.StatusMasterId == 2 && x.IsActive).ToListAsync();
            var groupCode = await _db.ProductionGroups.Where(x => x.Id == groupId).Select(x => x.GroupCode).FirstOrDefaultAsync();
            foreach (var item in activeOrderOperators) { item.IsActive = false; item.RemovedAt = now; AddLog(item.ProductionWorkOrderId, ProductionActivityType.OPERATOR_REMOVE, $"Operator {item.PicCard?.EmployeeNo} - {item.PicCard?.FullName} left group {groupCode ?? "-"}"); }

            await _db.SaveChangesAsync();
            var currentShift = await GetCurrentShift(now);
            return ApiOk(ToActiveOperatorSummary([], currentShift), "All active operators removed.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("shift-masters")]
    public async Task<IActionResult> ShiftMasters()
    {
        var sortIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["SHIFT_1"] = 1,
            ["SHIFT_2"] = 2,
            ["SHIFT_3"] = 3,
            ["LONG_SHIFT_1"] = 4,
            ["LONG_SHIFT_2"] = 5
        };
        var shifts = await _db.ShiftMasters.AsNoTracking()
            .ToListAsync();

        return ApiOk(shifts
            .OrderBy(x => sortIndex.GetValueOrDefault(x.ShiftCode, int.MaxValue))
            .ThenBy(x => x.ShiftName)
            .ToList());
    }

    [RequirePageAccess("shift_master")]
    [HttpPost("shift-masters")]
    public async Task<IActionResult> CreateShiftMaster([FromBody] CreateShiftMasterRequest request)
    {
        try
        {
            var code = (request.ShiftCode ?? "").Trim().ToUpperInvariant();
            var name = (request.ShiftName ?? "").Trim();
            if (code.Length == 0 || code.Length > 50 || name.Length == 0 || name.Length > 100)
                throw new ArgumentException("Shift code and name are required (maximum 50 and 100 characters).");
            var type = NormalizeText(request.ShiftType);
            if (type?.Length > 30) throw new ArgumentException("Shift type is too long.");
            if (await _db.ShiftMasters.AnyAsync(x => x.ShiftCode == code))
                throw new ArgumentException("Shift code is already registered.");
            var start = ParseSchedule(request.StartSchedule);
            var finish = ParseSchedule(request.FinishSchedule);
            if (!start.HasValue || !finish.HasValue) throw new ArgumentException("Start and finish schedules are required.");
            if (start == finish) throw new ArgumentException("Start and finish schedules must be different.");
            var shift = new ShiftMaster { ShiftCode = code, ShiftName = name, ShiftType = type,
                StartSchedule = start, FinishSchedule = finish, IsActive = request.IsActive, CreatedAt = DateTime.Now };
            _db.ShiftMasters.Add(shift);
            await _db.SaveChangesAsync();
            return ApiCreated(shift, "Shift master created successfully.");
        }
        catch (DbUpdateException) { return ApiBadRequest(new ArgumentException("Shift code is already registered.")); }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [RequirePageAccess("shift_master")]
    [HttpPut("shift-masters/{id:int}")]
    public async Task<IActionResult> UpdateShiftMaster(int id, [FromBody] UpdateShiftMasterRequest request)
    {
        try
        {
            var shift = await _db.ShiftMasters.FindAsync(id);
            if (shift is null)
            {
                return ApiNotFound("Shift master was not found.");
            }

            if (string.IsNullOrWhiteSpace(request.ShiftName))
            {
                throw new ArgumentException("Shift name is required.");
            }

            shift.ShiftName = request.ShiftName.Trim();
            shift.ShiftType = NormalizeText(request.ShiftType);
            shift.StartSchedule = ParseSchedule(request.StartSchedule);
            shift.FinishSchedule = ParseSchedule(request.FinishSchedule);
            shift.IsActive = request.IsActive;

            await _db.SaveChangesAsync();
            return ApiOk(shift, "Shift master updated successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("production-lines")]
    public async Task<IActionResult> ProductionLines() =>
        ApiOk(await _db.ProductionLines.AsNoTracking().OrderBy(x => x.Id).ToListAsync());

    public sealed class SaveProductionLineRequest
    {
        public string? Name { get; set; }
    }

    [RequirePageAccess("line_master")]
    [HttpPost("production-lines")]
    public async Task<IActionResult> CreateProductionLine([FromBody] SaveProductionLineRequest request)
    {
        try
        {
            var name = request.Name?.Trim() ?? "";
            if (name.Length == 0 || name.Length > 50) throw new ArgumentException("Nama Line wajib diisi, maksimal 50 karakter.");
            if (await _db.ProductionLines.AnyAsync(x => x.Name == name)) throw new ArgumentException("Nama Line sudah digunakan.");
            var line = new ProductionLine { Name = name };
            _db.ProductionLines.Add(line);
            await _db.SaveChangesAsync();
            return ApiCreated(line, "Line berhasil ditambahkan.");
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    [RequirePageAccess("line_master")]
    [HttpPut("production-lines/{id:int}")]
    public async Task<IActionResult> UpdateProductionLine(int id, [FromBody] SaveProductionLineRequest request)
    {
        try
        {
            var line = await _db.ProductionLines.FindAsync(id);
            if (line is null) return ApiNotFound("Line tidak ditemukan.");
            var name = request.Name?.Trim() ?? "";
            if (name.Length == 0 || name.Length > 50) throw new ArgumentException("Nama Line wajib diisi, maksimal 50 karakter.");
            if (await _db.ProductionLines.AnyAsync(x => x.Id != id && x.Name == name)) throw new ArgumentException("Nama Line sudah digunakan.");
            line.Name = name;
            await _db.SaveChangesAsync();
            return ApiOk(line, "Line berhasil diperbarui.");
        }
        catch (Exception ex) { return ApiBadRequest(ex); }
    }

    private async Task ValidateParentLineAsync(int? id)
    {
        if (id.HasValue && !await _db.ProductionLines.AnyAsync(x => x.Id == id.Value))
            throw new ArgumentException("Line tidak ditemukan.");
    }

    [HttpGet("line-master")]
    public async Task<IActionResult> LineMaster([FromQuery] int page = 1, [FromQuery] int pageSize = 100, [FromQuery] bool? isActive = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.AreaMasters.AsNoTracking().AsQueryable();
        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        var totalData = await query.CountAsync();
        var totalPage = totalData == 0 ? 0 : (int)Math.Ceiling(totalData / (double)pageSize);
        var items = await query
            .OrderBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new
        {
            success = true,
            statusCode = StatusCodes.Status200OK,
            message = "Get area master success.",
            data = items,
            pagination = new
            {
                currentPage = page,
                pageSize,
                totalData,
                totalPage,
                hasPreviousPage = page > 1,
                hasNextPage = page < totalPage
            }
        });
    }

    [RequirePageAccess("line_master")]
    [HttpPost("line-master")]
    public async Task<IActionResult> CreateLineMaster([FromBody] SaveAreaMasterRequest request)
    {
        try
        {
            var lineNo = request.RawLineNo.Trim().ToUpperInvariant();
            var lineName = request.RawLineName.Trim();

            if (string.IsNullOrWhiteSpace(lineNo))
            {
                throw new ArgumentException("Area No is required.");
            }

            if (string.IsNullOrWhiteSpace(lineName))
            {
                throw new ArgumentException("Area Name is required.");
            }

            if (await _db.AreaMasters.AnyAsync(x => x.AreaCode == lineNo && x.ParentLineId == request.ParentLineId))
            {
                throw new ArgumentException("Area No sudah digunakan pada Line ini.");
            }

            await ValidateParentLineAsync(request.ParentLineId);

            if (await _db.AreaMasters.AnyAsync(x => x.AreaName == lineName && x.ParentLineId == request.ParentLineId))
            {
                throw new ArgumentException("Area Name is already used in this Line.");
            }

            var now = DateTime.Now;
            var line = new AreaMaster
            {
                ParentLineId = request.ParentLineId,
                AreaCode = lineNo,
                AreaName = lineName,
                Description = NormalizeText(request.Description),
                IsActive = request.IsActive,
                CreatedAt = now,
                UpdatedAt = now
            };

            _db.AreaMasters.Add(line);
            await _db.SaveChangesAsync();
            await _db.Entry(line).Reference(x => x.ParentLine).LoadAsync();
            return ApiCreated(line, "Area master created successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("line_master")]
    [HttpPut("line-master/{id:int}")]
    public async Task<IActionResult> UpdateLineMaster(int id, [FromBody] SaveAreaMasterRequest request)
    {
        try
        {
            var area = await _db.AreaMasters.FindAsync(id);
            if (area is null)
            {
                return ApiNotFound("Area master was not found.");
            }

            var lineNo = request.RawLineNo.Trim().ToUpperInvariant();
            var lineName = request.RawLineName.Trim();

            if (string.IsNullOrWhiteSpace(lineNo))
            {
                throw new ArgumentException("Area No is required.");
            }

            if (string.IsNullOrWhiteSpace(lineName))
            {
                throw new ArgumentException("Area Name is required.");
            }

            var parentLineId = request.ParentLineSpecified ? request.ParentLineId : area.ParentLineId;
            if (await _db.AreaMasters.AnyAsync(x => x.Id != id && x.AreaCode == lineNo && x.ParentLineId == parentLineId))
            {
                throw new ArgumentException("Area No sudah digunakan pada Line ini.");
            }

            await ValidateParentLineAsync(parentLineId);
            if (await _db.AreaMasters.AnyAsync(x => x.Id != id && x.AreaName == lineName && x.ParentLineId == parentLineId))
            {
                throw new ArgumentException("Area Name is already used in this Line.");
            }

            area.ParentLineId = parentLineId;
            area.AreaCode = lineNo;
            area.AreaName = lineName;
            area.Description = NormalizeText(request.Description);
            area.IsActive = request.IsActive;
            area.UpdatedAt = DateTime.Now;

            await _db.SaveChangesAsync();
            await _db.Entry(area).Reference(x => x.ParentLine).LoadAsync();
            return ApiOk(area, "Area master updated successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("unit-master")]
    public async Task<IActionResult> UnitMaster([FromQuery] int page = 1, [FromQuery] int pageSize = 100, [FromQuery] bool? isActive = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.UnitMasters.AsNoTracking().AsQueryable();
        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        var totalData = await query.CountAsync();
        var totalPage = totalData == 0 ? 0 : (int)Math.Ceiling(totalData / (double)pageSize);
        var items = await query
            .OrderBy(x => x.UnitName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new
        {
            success = true,
            statusCode = StatusCodes.Status200OK,
            message = "Get unit master success.",
            data = items,
            pagination = new
            {
                currentPage = page,
                pageSize,
                totalData,
                totalPage,
                hasPreviousPage = page > 1,
                hasNextPage = page < totalPage
            }
        });
    }

    [RequirePageAccess("line_master")]
    [HttpPost("unit-master")]
    public async Task<IActionResult> CreateUnitMaster([FromBody] SaveUnitMasterRequest request)
    {
        try
        {
            var unitCode = request.UnitCode.Trim().ToUpperInvariant();
            var unitName = request.UnitName.Trim();

            if (string.IsNullOrWhiteSpace(unitCode))
            {
                throw new ArgumentException("Unit Code is required.");
            }

            if (string.IsNullOrWhiteSpace(unitName))
            {
                throw new ArgumentException("Unit Name is required.");
            }

            if (await _db.UnitMasters.AnyAsync(x => x.UnitCode == unitCode))
            {
                throw new InvalidOperationException("Unit Code is already used.");
            }

            if (await _db.UnitMasters.AnyAsync(x => x.UnitName == unitName))
            {
                throw new InvalidOperationException("Unit Name is already used.");
            }

            var now = DateTime.Now;
            var unit = new UnitMaster
            {
                UnitCode = unitCode,
                UnitName = unitName,
                Description = NormalizeText(request.Description),
                IsActive = request.IsActive,
                CreatedAt = now,
                UpdatedAt = now
            };

            _db.UnitMasters.Add(unit);
            await _db.SaveChangesAsync();
            return ApiCreated(unit, "Unit master created successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [RequirePageAccess("line_master")]
    [HttpPut("unit-master/{id:int}")]
    public async Task<IActionResult> UpdateUnitMaster(int id, [FromBody] SaveUnitMasterRequest request)
    {
        try
        {
            var unit = await _db.UnitMasters.FindAsync(id);
            if (unit is null)
            {
                return ApiNotFound("Unit master was not found.");
            }

            var unitCode = request.UnitCode.Trim().ToUpperInvariant();
            var unitName = request.UnitName.Trim();

            if (string.IsNullOrWhiteSpace(unitCode))
            {
                throw new ArgumentException("Unit Code is required.");
            }

            if (string.IsNullOrWhiteSpace(unitName))
            {
                throw new ArgumentException("Unit Name is required.");
            }

            if (await _db.UnitMasters.AnyAsync(x => x.Id != id && x.UnitCode == unitCode))
            {
                throw new InvalidOperationException("Unit Code is already used.");
            }

            if (await _db.UnitMasters.AnyAsync(x => x.Id != id && x.UnitName == unitName))
            {
                throw new InvalidOperationException("Unit Name is already used.");
            }

            unit.UnitCode = unitCode;
            unit.UnitName = unitName;
            unit.Description = NormalizeText(request.Description);
            unit.IsActive = request.IsActive;
            unit.UpdatedAt = DateTime.Now;

            await _db.SaveChangesAsync();
            return ApiOk(unit, "Unit master updated successfully.");
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [HttpGet("remaining-history")]
    public async Task<IActionResult> RemainingHistory([FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate, [FromQuery] string? search, [FromQuery] ProductionWorkOrderStatus? status, [FromQuery] int? workOrderId = null)
    {
        if (startDate.HasValue && endDate.HasValue && startDate.Value.Date > endDate.Value.Date)
            return BadRequest("End date must be on or after start date.");
        var query = RemainingHistoryQuery(startDate, endDate, search, status);
        if (workOrderId.HasValue) query = query.Where(x => x.ProductionWorkOrderId == workOrderId.Value);
        var logs = await query.ToListAsync();
        return ApiOk(logs.Select(x => new {
            id = x.Id, order_number = x.ProductionWorkOrder!.OrderNumber,
            lot_no = x.ProductionWorkOrder.ReleaseProductionOrderDetail?.LotNo,
            project_no = x.ProductionWorkOrder.ReleaseProductionOrderDetail?.ProjectNo,
            reason = x.Remarks, created_at = x.CreatedAt, username = x.User?.FullName ?? x.User?.Username,
            current_status = x.ProductionWorkOrder.Status
        }).ToList());
    }

    [HttpGet("remaining-history/export")]
    public async Task<IActionResult> ExportRemainingHistory([FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate, [FromQuery] string? search, [FromQuery] ProductionWorkOrderStatus? status)
    {
        if (startDate.HasValue && endDate.HasValue && startDate.Value.Date > endDate.Value.Date)
            return BadRequest("End date must be on or after start date.");
        var logs = await RemainingHistoryQuery(startDate, endDate, search, status).ToListAsync();
        var file = new RemainingHistoryExcelExporter().Export(logs, startDate, endDate, search, status);
        return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Remaining-History-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    private IQueryable<ProductionActivityLog> RemainingHistoryQuery(DateTime? startDate, DateTime? endDate, string? search, ProductionWorkOrderStatus? status)
    {
        var query = ActivityLogReportQuery().Where(x => x.ActivityType == ProductionActivityType.WORK_REMAINING && x.ProductionWorkOrder != null);
        if (startDate.HasValue) query = query.Where(x => x.CreatedAt >= startDate.Value.Date);
        if (endDate.HasValue) query = query.Where(x => x.CreatedAt < endDate.Value.Date.AddDays(1));
        if (status.HasValue) { var statusId = ProductionStatusMaster.ToId(status.Value); query = query.Where(x => x.ProductionWorkOrder!.StatusMasterId == statusId); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.ProductionWorkOrder!.OrderNumber.Contains(term) ||
                (x.ProductionWorkOrder.ReleaseProductionOrderDetail != null &&
                 ((x.ProductionWorkOrder.ReleaseProductionOrderDetail.LotNo != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail.LotNo.Contains(term)) ||
                  (x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectNo != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectNo.Contains(term)))));
        }
        return query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id);
    }

    [HttpGet("activity-logs")]
    public async Task<IActionResult> ActivityLogs(
        [FromQuery] int? workOrderId,
        [FromQuery] DateTime? date,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] string? search)
    {
        var range = ResolveActivityLogDateRange(date, startDate, endDate, defaultToLastSevenDays: false);
        var query = ApplyActivityLogFilters(ActivityLogReportQuery(), workOrderId, range.Start, range.EndExclusive, search);

        var logs = await query.OrderByDescending(x => x.CreatedAt).Take(250)
            .Select(x => new
            {
                id = x.Id,
                production_work_order_id = x.ProductionWorkOrderId,
                order_number = x.ProductionWorkOrder != null ? x.ProductionWorkOrder.OrderNumber : null,
                user_id = x.UserId,
                username = x.User != null ? x.User.Username : null,
                pic_name = x.User != null ? x.User.FullName : null,
                employee_no = x.User != null ? x.User.Username : null,
                activity_type = x.ActivityType,
                remarks = x.Remarks,
                lot_no = x.ProductionWorkOrder != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail != null
                    ? x.ProductionWorkOrder.ReleaseProductionOrderDetail.LotNo
                    : null,
                project_no = x.ProductionWorkOrder != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail != null
                    ? x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectNo
                    : null,
                project_name = x.ProductionWorkOrder != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectMaster != null
                    ? x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectMaster.ProjectName
                    : null,
                weight = x.ProductionWorkOrder != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail != null
                    ? x.ProductionWorkOrder.ReleaseProductionOrderDetail.Weight
                    : null,
                created_at = x.CreatedAt
            })
            .ToListAsync();
        return ApiOk(logs);
    }

    [HttpGet("activity-logs/export")]
    public async Task<IActionResult> ExportActivityLogs(
        [FromQuery] int? workOrderId,
        [FromQuery] DateTime? date,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] string? search,
        [FromQuery] bool allDates = false)
    {
        var range = ResolveActivityLogDateRange(date, startDate, endDate, defaultToLastSevenDays: !allDates);
        var logs = await ApplyActivityLogFilters(ActivityLogReportQuery(), workOrderId, range.Start, range.EndExclusive, search)
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .Take(10000)
            .ToListAsync();

        var rows = logs.Select(ToActivityReportRow).ToList();
        var exporter = new ProductionActivityExcelExporter();
        var fileContent = exporter.Export(rows, new ProductionActivityReportContext(
            range.DisplayStart,
            range.DisplayEnd,
            DateTime.Now));
        var fileName = $"Production-Activity-{DateTime.Now:yyyyMMdd-HHmm}.xlsx";

        return File(
            fileContent,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    private IQueryable<ProductionActivityLog> ActivityLogReportQuery() =>
        _db.ProductionActivityLogs.AsNoTracking()
            .Include(x => x.ProductionWorkOrder!)
                .ThenInclude(x => x.ReleaseProductionOrderDetail)
                    .ThenInclude(x => x!.ProjectMaster)
            .Include(x => x.User);

    private static IQueryable<ProductionActivityLog> ApplyActivityLogFilters(
        IQueryable<ProductionActivityLog> query,
        int? workOrderId,
        DateTime? start,
        DateTime? endExclusive,
        string? search)
    {
        if (workOrderId.HasValue)
        {
            query = query.Where(x => x.ProductionWorkOrderId == workOrderId.Value);
        }

        if (start.HasValue)
        {
            query = query.Where(x => x.CreatedAt >= start.Value);
        }

        if (endExclusive.HasValue)
        {
            query = query.Where(x => x.CreatedAt < endExclusive.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.ProductionWorkOrder != null &&
                (x.ProductionWorkOrder.OrderNumber.Contains(term) ||
                 (x.ProductionWorkOrder.ReleaseProductionOrderDetail != null &&
                  ((x.ProductionWorkOrder.ReleaseProductionOrderDetail.LotNo != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail.LotNo.Contains(term)) ||
                   (x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectNo != null && x.ProductionWorkOrder.ReleaseProductionOrderDetail.ProjectNo.Contains(term))))));
        }

        return query;
    }

    private static ActivityLogDateRange ResolveActivityLogDateRange(
        DateTime? date,
        DateTime? startDate,
        DateTime? endDate,
        bool defaultToLastSevenDays)
    {
        var now = DateTime.Now;

        if (date.HasValue)
        {
            var selectedDate = date.Value.Date;
            return new ActivityLogDateRange(
                selectedDate,
                ResolveEndExclusive(selectedDate, now),
                selectedDate,
                selectedDate);
        }

        var start = startDate?.Date;
        var endDisplay = endDate?.Date;

        if (!start.HasValue && !endDisplay.HasValue && defaultToLastSevenDays)
        {
            start = now.Date.AddDays(-7);
            endDisplay = now.Date;
        }

        if (start.HasValue && endDisplay.HasValue && endDisplay.Value < start.Value)
        {
            (start, endDisplay) = (endDisplay, start);
        }

        return new ActivityLogDateRange(
            start,
            endDisplay.HasValue ? ResolveEndExclusive(endDisplay.Value, now) : null,
            start,
            endDisplay);
    }

    private static DateTime ResolveEndExclusive(DateTime endDate, DateTime now) =>
        endDate.Date >= now.Date ? now.AddSeconds(1) : endDate.Date.AddDays(1);

    private static ProductionActivityReportRow ToActivityReportRow(ProductionActivityLog log)
    {
        var order = log.ProductionWorkOrder;
        var rpo = order?.ReleaseProductionOrderDetail;
        var user = log.User;

        return new ProductionActivityReportRow(
            log.CreatedAt,
            order?.OrderNumber ?? $"Order #{log.ProductionWorkOrderId}",
            rpo?.LotNo ?? "-",
            rpo?.ProjectNo ?? "-",
            rpo?.ProjectMaster?.ProjectName ?? "-",
            rpo?.Weight,
            user?.FullName ?? user?.Username ?? "System",
            log.ActivityType.ToString().Replace("_", " "),
            log.Remarks ?? "-");
    }

    private sealed record ActivityLogDateRange(
        DateTime? Start,
        DateTime? EndExclusive,
        DateTime? DisplayStart,
        DateTime? DisplayEnd);

    private IQueryable<ProductionWorkOrder> WorkOrderQuery() =>
        _db.ProductionWorkOrders.AsNoTracking()
            .Include(x => x.Group)
            .Include(x => x.ShiftMaster)
            .Include(x => x.AreaMaster)
            .Include(x => x.ReleaseProductionOrderDetail)
                .ThenInclude(x => x!.ProjectMaster)
            .Include(x => x.Operators)
                .ThenInclude(x => x.PicCard)
            .Include(x => x.Operators)
                .ThenInclude(x => x.ShiftMaster);

    private IQueryable<ProductionWorkOrder> WorkOrderWithSnapshotsQuery() =>
        WorkOrderQuery()
            .Include(x => x.OperatorSnapshots)
                .ThenInclude(x => x.PicCard)
            .Include(x => x.OperatorSnapshots)
                .ThenInclude(x => x.ShiftMaster);

    private Task<ProductionWorkOrder?> FindWorkOrder(int id) =>
        _db.ProductionWorkOrders
            .Include(x => x.Group)
            .Include(x => x.ShiftMaster)
            .Include(x => x.AreaMaster)
            .Include(x => x.ReleaseProductionOrderDetail)
            .Include(x => x.Operators)
                .ThenInclude(x => x.PicCard)
            .Include(x => x.Operators)
                .ThenInclude(x => x.ShiftMaster)
            .FirstOrDefaultAsync(x => x.Id == id);

    private IQueryable<ProductionActiveOperator> ActiveOperatorQuery() =>
        _db.ProductionActiveOperators.AsNoTracking()
            .Include(x => x.PicCard)
            .Include(x => x.ShiftMaster)
            .Where(x => x.IsActive)
            .OrderBy(x => x.ScannedAt);

    private async Task ReloadWorkOrder(ProductionWorkOrder order)
    {
        await _db.Entry(order).Reference(x => x.Group).LoadAsync();
        await _db.Entry(order).Reference(x => x.ShiftMaster).LoadAsync();
        await _db.Entry(order).Reference(x => x.AreaMaster).LoadAsync();
        await _db.Entry(order).Reference(x => x.ReleaseProductionOrderDetail).LoadAsync();
        _db.Entry(order).Collection(x => x.Operators).IsLoaded = false;
        await _db.Entry(order).Collection(x => x.Operators).LoadAsync();
        foreach (var workOrderOperator in order.Operators)
        {
            await _db.Entry(workOrderOperator).Reference(x => x.PicCard).LoadAsync();
            await _db.Entry(workOrderOperator).Reference(x => x.ShiftMaster).LoadAsync();
        }
    }

    private void AddLog(int workOrderId, ProductionActivityType activityType, string? remarks)
    {
        _db.ProductionActivityLogs.Add(new ProductionActivityLog
        {
            ProductionWorkOrderId = workOrderId,
            UserId = GetCurrentUserId(),
            ActivityType = activityType,
            Remarks = remarks,
            CreatedAt = DateTime.Now
        });
    }

    private int? GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out var userId) ? userId : null;
    }

    private static ProductionIntegrationSettingResponse ToSettingResponse(ProductionIntegrationSetting setting) =>
        new()
        {
            SettingKey = setting.SettingKey,
            BaseUrl = setting.BaseUrl,
            EndpointPath = setting.EndpointPath,
            Username = setting.Username,
            PasswordSet = !string.IsNullOrWhiteSpace(setting.Password),
            FilterFieldName = setting.FilterFieldName,
            Top = setting.Top,
            Skip = setting.Skip,
            IsActive = setting.IsActive
        };

    private static string? NormalizeBaseUrl(string? value)
    {
        var normalized = NormalizeText(value)?.TrimEnd('/');
        return normalized;
    }

    private static string NormalizeEndpointPath(string? value, string defaultEndpointPath = "/fab-shiage-prod-res/")
    {
        var normalized = NormalizeText(value) ?? defaultEndpointPath;
        return normalized.StartsWith('/') ? normalized : $"/{normalized}";
    }

    private static string NormalizeSettingKey(string? value)
    {
        var normalized = NormalizeText(value)?.ToLowerInvariant();
        if (normalized is null || normalized.Any(x => !char.IsLetterOrDigit(x) && x != '_' && x != '-'))
        {
            throw new ArgumentException("Setting key is invalid.");
        }

        return normalized;
    }

    private static string GetDefaultEndpointPath(string settingKey) => settingKey switch
    {
        ShiageLotNoSettingKey => "/fab-shiage-prod-res/",
        InternalSystemAuthSettingKey => "/auth/login",
        InternalSystemRefreshSettingKey => "/auth/refresh",
        _ => "/"
    };

    private static string GetDefaultFilterFieldName(string settingKey) => settingKey switch
    {
        ShiageLotNoSettingKey => "LOT_NO",
        _ => "-"
    };

    private static string NormalizeLineCode(string? value)
    {
        var normalized = NormalizeText(value) ?? "-";
        return normalized.Length <= 50 ? normalized : normalized[..50];
    }

    private async Task<ProductionIntegrationSetting> GetShiageLotNoSettingEntity()
    {
        return await GetIntegrationSettingEntity(ShiageLotNoSettingKey);
    }

    private async Task<ProductionIntegrationSetting> GetIntegrationSettingEntity(string settingKey)
    {
        var setting = await _db.ProductionIntegrationSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.SettingKey == settingKey);

        return setting ?? new ProductionIntegrationSetting
        {
            SettingKey = settingKey,
            BaseUrl = string.Empty,
            EndpointPath = GetDefaultEndpointPath(settingKey),
            FilterFieldName = GetDefaultFilterFieldName(settingKey),
            Top = 1,
            Skip = 0,
            IsActive = false
        };
    }

    private async Task<ShiageLotNoResult?> FetchShiageLotNo(string lotNo, string? lineNo = null)
    {
        var setting = await GetShiageLotNoSettingEntity();
        if (!setting.IsActive || string.IsNullOrWhiteSpace(setting.BaseUrl))
        {
            return null;
        }

        var url = BuildShiageUrl(setting, lotNo, lineNo);
        using var response = await SendShiageRequest(url);
        var content = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(BuildShiageErrorMessage(url, response, content));
        }

        using var document = JsonDocument.Parse(content);
        var rows = ResolveShiageDataRows(document.RootElement).Select(ToShiageLotNoResult).ToList();
        if (lineNo is not null)
            rows = rows.Where(row => string.Equals(NormalizeText(row.Line), lineNo, StringComparison.OrdinalIgnoreCase)).ToList();
        var lines = rows.Select(row => NormalizeText(row.Line)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (lines.Count > 1)
            throw new ArgumentException("Lot ditemukan pada lebih dari satu Line di Shiage. Scan barcode yang menyertakan kode Line.");
        return rows.FirstOrDefault();
    }

    private static string BuildShiageUrl(ProductionIntegrationSetting setting, string? lotNo, string? lineNo = null)
    {
        var baseUrl = NormalizeBaseUrl(setting.BaseUrl) ?? string.Empty;
        var endpointPath = NormalizeEndpointPath(setting.EndpointPath);
        var filterFieldName = NormalizeText(setting.FilterFieldName) ?? "LOT_NO";
        var query = new Dictionary<string, string>();

        if (!string.IsNullOrWhiteSpace(lotNo))
        {
            var filterValue = lotNo.Replace("'", "''");
            var filter = $"{filterFieldName} eq '{filterValue}'";
            var normalizedLineNo = NormalizeText(lineNo);
            if (!string.IsNullOrWhiteSpace(normalizedLineNo))
            {
                filter += $" and LINE eq '{normalizedLineNo.Replace("'", "''")}'";
            }

            query["$filter"] = filter;
        }

        var queryString = string.Join("&", query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));

        return string.IsNullOrWhiteSpace(queryString)
            ? $"{baseUrl}{endpointPath}"
            : $"{baseUrl}{endpointPath}?{queryString}";
    }

    private static string BuildShiageErrorMessage(string url, HttpResponseMessage response, string content)
    {
        var preview = string.IsNullOrWhiteSpace(content)
            ? response.ReasonPhrase ?? "No response body."
            : content.Trim();
        if (preview.Length > 500)
        {
            preview = $"{preview[..500]}...";
        }

        return $"Shiage endpoint failed with status {(int)response.StatusCode}. URL: {url}. Response: {preview}";
    }

    private async Task<HttpResponseMessage> SendShiageRequest(string url)
    {
        var client = _httpClientFactory.CreateClient();
        string? token;
        try
        {
            token = await GetExternalAccessToken();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                BuildExternalAuthErrorMessage("Autentikasi otomatis Shiage gagal", ex), ex);
        }

        var response = await client.SendAsync(CreateShiageRequest(url, token));
        if (!IsExternalAuthFailure(response))
        {
            return response;
        }

        var rejectedStatus = (int)response.StatusCode;
        response.Dispose();
        // A 401/403 from Shiage means the cached access token was rejected.
        // Re-authenticate with the credentials saved in Settings instead of
        // trying the cached refresh token again.
        try
        {
            token = await GetExternalAccessToken(forceLogin: true);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                BuildExternalAuthErrorMessage($"Shiage menolak token (HTTP {rejectedStatus}) dan login ulang gagal", ex), ex);
        }

        var retryResponse = await client.SendAsync(CreateShiageRequest(url, token));
        if (IsExternalAuthFailure(retryResponse))
        {
            var retryStatus = (int)retryResponse.StatusCode;
            var retryContent = await retryResponse.Content.ReadAsStringAsync();
            retryResponse.Dispose();
            var detail = string.IsNullOrWhiteSpace(retryContent) ? string.Empty : $" Detail server: {retryContent.Trim()[..Math.Min(retryContent.Trim().Length, 300)]}";
            throw new InvalidOperationException(
                $"Login ulang ke Shiage berhasil, tetapi endpoint tetap menolak akses (HTTP {retryStatus}). Periksa izin akun atau akses endpoint.{detail}");
        }

        return retryResponse;
    }

    private static bool IsExternalAuthFailure(HttpResponseMessage response) =>
        response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden;

    private static string BuildExternalAuthErrorMessage(string context, Exception exception) => exception switch
    {
        HttpRequestException => $"{context}. Tidak dapat terhubung ke server autentikasi. Periksa layanan server, alamat/port login dan refresh di Settings, serta jaringan. Detail: {exception.Message}",
        OperationCanceledException => $"{context}. Permintaan ke server autentikasi dibatalkan atau melewati batas waktu. Periksa layanan server dan jaringan. Detail: {exception.Message}",
        _ => $"{context}. Detail: {exception.Message}"
    };

    private static void ClearExternalTokenCache(string settingKey)
    {
        if (settingKey is InternalSystemAuthSettingKey or InternalSystemRefreshSettingKey)
        {
            CachedExternalToken = null;
        }
    }

    private static HttpRequestMessage CreateShiageRequest(string url, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private async Task<string?> GetExternalAccessToken(bool forceLogin = false)
    {
        var authSetting = await GetIntegrationSettingEntity(InternalSystemAuthSettingKey);
        if (!authSetting.IsActive)
        {
            return null;
        }

        var baseUrl = NormalizeBaseUrl(authSetting.BaseUrl);
        var endpointPath = NormalizeEndpointPath(authSetting.EndpointPath, GetDefaultEndpointPath(InternalSystemAuthSettingKey));
        var username = NormalizeText(authSetting.Username);
        var password = NormalizeText(authSetting.Password);

        if (baseUrl is null || username is null || password is null)
        {
            return null;
        }

        var cacheKey = $"{baseUrl}|{username}";
        if (!forceLogin && CachedExternalToken is { } cachedToken &&
            cachedToken.CacheKey == cacheKey &&
            cachedToken.ExpiresAt > DateTimeOffset.Now.AddMinutes(1))
        {
            return cachedToken.AccessToken;
        }

        await ExternalTokenLock.WaitAsync();
        try
        {
            if (!forceLogin && CachedExternalToken is { } lockedToken &&
                lockedToken.CacheKey == cacheKey &&
                lockedToken.ExpiresAt > DateTimeOffset.Now.AddMinutes(1))
            {
                return lockedToken.AccessToken;
            }

            if (!forceLogin && CachedExternalToken is { RefreshToken: { Length: > 0 } refreshToken } &&
                CachedExternalToken.CacheKey == cacheKey)
            {
                ExternalAuthToken? refreshedToken = null;
                try
                {
                    refreshedToken = await RefreshExternalAccessToken(refreshToken, baseUrl, cacheKey);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
                {
                    // A refresh transport failure or malformed response must not prevent
                    // recovery through the login endpoint using the saved credentials.
                    HttpContext.RequestServices.GetService<ILogger<ProductionControlController>>()?
                        .LogWarning("Shiage token refresh failed ({FailureType}); attempting login with saved credentials.", ex.GetType().Name);
                }
                if (refreshedToken is not null)
                {
                    CachedExternalToken = refreshedToken;
                    return refreshedToken.AccessToken;
                }
            }

            var loggedInToken = await LoginExternalAccessToken(baseUrl, endpointPath, username, password, cacheKey);
            CachedExternalToken = loggedInToken;
            return loggedInToken.AccessToken;
        }
        finally
        {
            ExternalTokenLock.Release();
        }
    }

    private async Task<ExternalAuthToken> LoginExternalAccessToken(
        string baseUrl,
        string endpointPath,
        string username,
        string password,
        string cacheKey)
    {
        var url = $"{baseUrl}{endpointPath}";
        using var response = await _httpClientFactory.CreateClient().PostAsJsonAsync(url, new
        {
            email = username,
            password
        });
        var content = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Login external failed with status {(int)response.StatusCode}: {content}");
        }

        var token = GetInternalLoginToken(content);
        if (token is null)
        {
            throw new InvalidOperationException("Login external succeeded but access token was not found.");
        }

        return new ExternalAuthToken(
            token,
            GetInternalRefreshToken(content),
            ResolveTokenExpiry(token),
            cacheKey);
    }

    private async Task<ExternalAuthToken?> RefreshExternalAccessToken(string refreshToken, string authBaseUrl, string cacheKey)
    {
        var storedRefreshSetting = await GetIntegrationSettingEntity(InternalSystemRefreshSettingKey);
        if (!storedRefreshSetting.IsActive)
        {
            return null;
        }

        var refreshBaseUrl = NormalizeBaseUrl(storedRefreshSetting.BaseUrl) ?? authBaseUrl;
        var refreshEndpointPath = NormalizeEndpointPath(
            storedRefreshSetting.EndpointPath,
            storedRefreshSetting.EndpointPath is { Length: > 0 }
                ? storedRefreshSetting.EndpointPath
                : GetDefaultEndpointPath(InternalSystemRefreshSettingKey));
        var separator = refreshEndpointPath.Contains('?') ? "&" : "?";
        var refreshUrl = $"{refreshBaseUrl}{refreshEndpointPath}{separator}refresh_token={Uri.EscapeDataString(refreshToken)}";

        using var response = await _httpClientFactory.CreateClient().PostAsync(refreshUrl, null);
        var content = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var token = GetInternalLoginToken(content);
        if (token is null)
        {
            return null;
        }

        return new ExternalAuthToken(
            token,
            GetInternalRefreshToken(content) ?? refreshToken,
            ResolveTokenExpiry(token),
            cacheKey);
    }

    private static DateTimeOffset ResolveTokenExpiry(string token)
    {
        var jwtExpiry = TryGetJwtExpiry(token);
        return jwtExpiry is not null && jwtExpiry > DateTimeOffset.Now
            ? jwtExpiry.Value
            : DateTimeOffset.Now.AddMinutes(50);
    }

    private static DateTimeOffset? TryGetJwtExpiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1]
                .Replace('-', '+')
                .Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("exp", out var expElement) &&
                expElement.TryGetInt64(out var exp))
            {
                return DateTimeOffset.FromUnixTimeSeconds(exp);
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static JsonElement? ResolveShiageDataElement(JsonElement root)
    {
        var data = TryGetProperty(root, "data") ?? root;
        if (data.ValueKind == JsonValueKind.Array)
        {
            return data.GetArrayLength() > 0 ? data[0] : null;
        }

        return data.ValueKind == JsonValueKind.Object ? data : null;
    }

    private static IEnumerable<JsonElement> ResolveShiageDataRows(JsonElement root)
    {
        var data = TryGetProperty(root, "data") ?? root;
        if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    yield return item;
                }
            }

            yield break;
        }

        if (data.ValueKind == JsonValueKind.Object)
        {
            yield return data;
        }
    }

    private static ShiageLotNoResult ToShiageLotNoResult(JsonElement data)
    {
        return new ShiageLotNoResult(
            ProjectNo: GetJsonString(data, "PROJECT_NO"),
            OrderNo: GetJsonString(data, "ORDER_NO"),
            LotNo: GetJsonString(data, "LOT_NO"),
            Weight: GetJsonDecimal(data, "WEIGHT"),
            ProjectName: GetJsonString(data, "PROJECT_NAME"),
            Line: GetJsonString(data, "LINE"),
            CutPlan: GetJsonDate(data, "CUT_PLAN"));
    }

    private static FabShiageProductionResultResponse ToFabShiageProductionResultResponse(JsonElement data)
    {
        return new FabShiageProductionResultResponse
        {
            ProjectNo = GetJsonString(data, "PROJECT_NO"),
            OrderNo = GetJsonString(data, "ORDER_NO"),
            LotNo = GetJsonString(data, "LOT_NO"),
            Weight = GetJsonDecimal(data, "WEIGHT"),
            ProjectName = GetJsonString(data, "PROJECT_NAME")
        };
    }

    private static JsonElement? TryGetProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? GetInternalLoginMessage(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            return GetJsonString(root, "message") ??
                GetJsonString(root, "error") ??
                GetJsonString(root, "statusText") ??
                GetJsonString(root, "status");
        }
        catch
        {
            return content.Length > 300 ? content[..300] : content;
        }
    }

    private static string? GetInternalLoginToken(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                return NormalizeText(root.GetString());
            }

            var data = TryGetProperty(root, "data");
            return GetJsonString(root, "token") ??
                GetJsonString(root, "access_token") ??
                GetJsonString(root, "accessToken") ??
                (data.HasValue ? GetJsonString(data.Value, "token") : null) ??
                (data.HasValue ? GetJsonString(data.Value, "access_token") : null) ??
                (data.HasValue ? GetJsonString(data.Value, "accessToken") : null);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetInternalRefreshToken(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            var root = document.RootElement;
            var data = TryGetProperty(root, "data");
            return GetJsonString(root, "refresh_token") ??
                GetJsonString(root, "refreshToken") ??
                (data.HasValue ? GetJsonString(data.Value, "refresh_token") : null) ??
                (data.HasValue ? GetJsonString(data.Value, "refreshToken") : null);
        }
        catch
        {
            return null;
        }
    }

    private static string? MaskToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        return token.Length <= 12 ? "********" : $"{token[..6]}...{token[^6..]}";
    }

    private static string? GetJsonString(JsonElement element, string name)
    {
        var value = TryGetProperty(element, name);
        return value.HasValue && value.Value.ValueKind != JsonValueKind.Null
            ? NormalizeText(value.Value.ToString())
            : null;
    }

    private static decimal? GetJsonDecimal(JsonElement element, string name)
    {
        var value = TryGetProperty(element, name);
        if (!value.HasValue || value.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.Value.ValueKind == JsonValueKind.Number && value.Value.TryGetDecimal(out var number))
        {
            return number;
        }

        return decimal.TryParse(value.Value.ToString(), out var parsed) ? parsed : null;
    }

    private static DateTime? GetJsonDate(JsonElement element, string name)
    {
        var value = GetJsonString(element, name);
        return DateTime.TryParse(value, out var parsed) ? parsed.Date : null;
    }

    private sealed record ShiageLotNoResult(
        string? ProjectNo,
        string? OrderNo,
        string? LotNo,
        decimal? Weight,
        string? ProjectName,
        string? Line,
        DateTime? CutPlan);

    private sealed record ExternalAuthToken(
        string AccessToken,
        string? RefreshToken,
        DateTimeOffset ExpiresAt,
        string CacheKey);

    private async Task<int?> UpsertProjectMaster(string? projectNo, string? projectName)
    {
        var normalizedProjectNo = NormalizeText(projectNo);
        if (normalizedProjectNo is null)
        {
            return null;
        }

        var normalizedProjectName = NormalizeText(projectName) ?? normalizedProjectNo;
        var now = DateTime.Now;
        var project = await _db.ProjectMasters.FirstOrDefaultAsync(x => x.ProjectNo == normalizedProjectNo);
        if (project is null)
        {
            project = new ProjectMaster
            {
                ProjectNo = normalizedProjectNo,
                CreatedAt = now
            };
            _db.ProjectMasters.Add(project);
        }

        project.ProjectName = normalizedProjectName;
        project.IsActive = true;
        project.UpdatedAt = now;

        if (project.Id == 0)
        {
            await _db.SaveChangesAsync();
        }

        return project.Id;
    }

    private async Task UpsertReleaseProductionOrderDetail(
        int workOrderId,
        string? orderNo,
        string? lotNo,
        string? projectNo,
        decimal? weight,
        string? projectName = null)
    {
        var normalizedOrderNo = NormalizeText(orderNo);
        var normalizedLotNo = NormalizeText(lotNo);
        var normalizedProjectNo = NormalizeText(projectNo);
        var normalizedWeight = weight.HasValue ? Math.Round(weight.Value, 3) : (decimal?)null;

        if (normalizedOrderNo is null &&
            normalizedLotNo is null &&
            normalizedProjectNo is null &&
            !normalizedWeight.HasValue)
        {
            return;
        }

        var detail = await _db.ReleaseProductionOrderDetails
            .FirstOrDefaultAsync(x => x.ProductionWorkOrderId == workOrderId);
        var now = DateTime.Now;

        if (detail is null)
        {
            detail = new ReleaseProductionOrderDetail
            {
                ProductionWorkOrderId = workOrderId,
                CreatedAt = now
            };
            _db.ReleaseProductionOrderDetails.Add(detail);
        }

        detail.OrderNo = normalizedOrderNo;
        detail.LotNo = normalizedLotNo;
        detail.ProjectNo = normalizedProjectNo;
        detail.ProjectMasterId = await UpsertProjectMaster(normalizedProjectNo, projectName);
        detail.Weight = normalizedWeight;
        detail.UpdatedAt = now;
    }

    private static IQueryable<ProductionWorkOrder> FilterDashboardOrders(IQueryable<ProductionWorkOrder> query, int? lineId, int? areaId, int? groupId)
    {
        if (lineId.HasValue)
            query = lineId == -1
                ? query.Where(x => x.AreaMasterId == null || x.AreaMaster!.ParentLineId == null)
                : query.Where(x => x.AreaMaster != null && x.AreaMaster.ParentLineId == lineId);
        if (areaId.HasValue)
            query = areaId == -1 ? query.Where(x => x.AreaMasterId == null) : query.Where(x => x.AreaMasterId == areaId);
        if (groupId.HasValue)
            query = query.Where(x => x.GroupId == groupId);
        return query;
    }

    private async Task<(List<ProductionDailyShiftOutput> Daily, List<ProductionDailyShiftOutput> ByLine, List<ProductionDailyShiftOutput> ByArea, List<ProductionDailyShiftOutput> ByGroup)> GetDailyShiftOutputsForDates(List<DateTime> workDates, int? lineId, int? areaId, int? groupId)
    {
        var startDate = workDates.First();
        var endDate = workDates.Last().AddDays(1);
        var completedStatusId = ProductionStatusMaster.ToId(ProductionWorkOrderStatus.FINISH);
        var completedOrders = await FilterDashboardOrders(_db.ProductionWorkOrders.AsNoTracking()
            .Include(x => x.ShiftMaster)
            .Include(x => x.AreaMaster).ThenInclude(x => x!.ParentLine)
            .Include(x => x.ReleaseProductionOrderDetail), lineId, areaId, groupId)
            .Where(x => x.StatusMasterId == completedStatusId &&
                x.CompletedAt.HasValue &&
                x.CompletedAt.Value >= startDate &&
                x.CompletedAt.Value < endDate)
            .ToListAsync();

        ProductionDailyShiftOutput Summarize(List<ProductionWorkOrder> orders, DateTime date, string label) =>
            new ProductionDailyShiftOutput
            {
                Date = date,
                DateLabel = label,
                Shift1Count = orders.Count(x => IsShift(x.ShiftMaster, "SHIFT_1")),
                Shift2Count = orders.Count(x => IsShift(x.ShiftMaster, "SHIFT_2")),
                Shift3Count = orders.Count(x => IsShift(x.ShiftMaster, "SHIFT_3")),
                Shift1Weight = orders.Where(x => IsShift(x.ShiftMaster, "SHIFT_1")).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                Shift2Weight = orders.Where(x => IsShift(x.ShiftMaster, "SHIFT_2")).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m),
                Shift3Weight = orders.Where(x => IsShift(x.ShiftMaster, "SHIFT_3")).Sum(x => x.ReleaseProductionOrderDetail?.Weight ?? 0m)
            };

        var daily = workDates.Select(date => Summarize(
            completedOrders.Where(x => x.CompletedAt!.Value.Date == date).ToList(), date, date.ToString("dd MMM"))).ToList();
        var linesQuery = _db.ProductionLines.AsNoTracking().AsQueryable();
        if (lineId.HasValue)
            linesQuery = linesQuery.Where(x => x.Id == lineId.Value);
        if (areaId.HasValue)
            linesQuery = linesQuery.Where(line => _db.AreaMasters.Any(area => area.Id == areaId.Value && area.ParentLineId == line.Id));
        var lines = await linesQuery.OrderBy(x => x.Name).ToListAsync();
        var byLine = lines.Select(line => Summarize(
            completedOrders.Where(x => x.AreaMaster?.ParentLineId == line.Id).ToList(), startDate, line.Name)).ToList();
        var unassignedOrders = completedOrders.Where(x => x.AreaMaster?.ParentLineId == null).ToList();
        if (unassignedOrders.Count > 0)
            byLine.Add(Summarize(unassignedOrders, startDate, "Line belum diisi"));
        var areasQuery = _db.AreaMasters.AsNoTracking().Include(x => x.ParentLine).AsQueryable();
        if (lineId.HasValue)
            areasQuery = lineId == -1 ? areasQuery.Where(x => x.ParentLineId == null) : areasQuery.Where(x => x.ParentLineId == lineId);
        if (areaId.HasValue) areasQuery = areasQuery.Where(x => x.Id == areaId.Value);
        if (groupId.HasValue) areasQuery = areasQuery.Where(x => _db.ProductionGroups.Any(g => g.Id == groupId.Value && g.AreaMasterId == x.Id));
        var areas = await areasQuery.OrderBy(x => x.ParentLine!.Name).ThenBy(x => x.AreaName).ToListAsync();
        var byArea = areas.Select(area => Summarize(
            completedOrders.Where(x => x.AreaMasterId == area.Id).ToList(), startDate,
            $"{area.ParentLine?.Name ?? "Line belum diisi"} / {area.AreaName}")).ToList();
        var noAreaOrders = completedOrders.Where(x => x.AreaMasterId == null).ToList();
        if (noAreaOrders.Count > 0) byArea.Add(Summarize(noAreaOrders, startDate, "Area belum diisi"));
        var groupsQuery = _db.ProductionGroups.AsNoTracking().Include(x => x.AreaMaster).ThenInclude(x => x!.ParentLine).AsQueryable();
        if (lineId.HasValue)
            groupsQuery = lineId == -1 ? groupsQuery.Where(x => x.AreaMaster!.ParentLineId == null) : groupsQuery.Where(x => x.AreaMaster!.ParentLineId == lineId);
        if (areaId.HasValue) groupsQuery = groupsQuery.Where(x => x.AreaMasterId == areaId.Value);
        if (groupId.HasValue) groupsQuery = groupsQuery.Where(x => x.Id == groupId.Value);
        var groups = await groupsQuery.OrderBy(x => x.AreaMaster!.ParentLine!.Name).ThenBy(x => x.AreaMaster!.AreaName).ThenBy(x => x.GroupCode).ToListAsync();
        var byGroup = groups.Select(group => Summarize(
            completedOrders.Where(x => x.GroupId == group.Id).ToList(), startDate,
            $"{group.AreaMaster?.ParentLine?.Name ?? "Line belum diisi"} / {group.AreaMaster?.AreaName ?? "Area belum diisi"} / {group.GroupCode}")).ToList();
        var noGroupOrders = completedOrders.Where(x => x.GroupId == null).ToList();
        if (noGroupOrders.Count > 0) byGroup.Add(Summarize(noGroupOrders, startDate, "Group belum diisi"));
        return (daily, byLine, byArea, byGroup);
    }

    private static List<DateTime> GetPreviousWorkDates(DateTime selectedDate, int totalDays)
    {
        var dates = new List<DateTime>();
        var currentDate = selectedDate.Date;
        while (dates.Count < totalDays)
        {
            if (currentDate.DayOfWeek != DayOfWeek.Saturday && currentDate.DayOfWeek != DayOfWeek.Sunday)
            {
                dates.Add(currentDate);
            }

            currentDate = currentDate.AddDays(-1);
        }

        dates.Reverse();
        return dates;
    }

    private static bool IsShift(ShiftMaster? shift, string shiftCode)
    {
        var shiftText = $"{shift?.ShiftCode} {shift?.ShiftName}".ToUpperInvariant();
        return shiftCode switch
        {
            "SHIFT_1" => shiftText.Contains("SHIFT_1") || shiftText.Contains("SHIFT 1"),
            "SHIFT_2" => shiftText.Contains("SHIFT_2") || shiftText.Contains("SHIFT 2"),
            "SHIFT_3" => shiftText.Contains("SHIFT_3") || shiftText.Contains("SHIFT 3"),
            _ => false
        };
    }

    private async Task SaveFinishOperatorSnapshots(ProductionWorkOrder order, DateTime completedAt)
    {
        var activeOperators = await ActiveOperatorQuery().Where(x => x.GroupId == order.GroupId).ToListAsync();
        var snapshots = activeOperators.Count > 0
            ? CreateSnapshotsFromActiveOperators(order.Id, ProductionOperatorSnapshotType.FINISH, activeOperators, order.ShiftMaster, completedAt)
            : CreateSnapshotsFromWorkOrderOperators(order, ProductionOperatorSnapshotType.FINISH, completedAt);

        await ReplaceOperatorSnapshots(order.Id, ProductionOperatorSnapshotType.FINISH, snapshots);
    }

    private async Task ReplaceOperatorSnapshots(
        int workOrderId,
        ProductionOperatorSnapshotType snapshotType,
        IEnumerable<ProductionWorkOrderOperatorSnapshot> snapshots)
    {
        await ClearOperatorSnapshots(workOrderId, snapshotType);
        _db.ProductionWorkOrderOperatorSnapshots.AddRange(snapshots
            .GroupBy(x => x.PicCardId)
            .Select(x => x.OrderBy(item => item.ScannedAt).First()));
    }

    private async Task ClearOperatorSnapshots(int workOrderId, ProductionOperatorSnapshotType snapshotType)
    {
        var existingSnapshots = await _db.ProductionWorkOrderOperatorSnapshots
            .Where(x => x.ProductionWorkOrderId == workOrderId && x.SnapshotType == snapshotType)
            .ToListAsync();
        _db.ProductionWorkOrderOperatorSnapshots.RemoveRange(existingSnapshots);
    }

    private static List<ProductionWorkOrderOperatorSnapshot> CreateSnapshotsFromActiveOperators(
        int workOrderId,
        ProductionOperatorSnapshotType snapshotType,
        IEnumerable<ProductionActiveOperator> activeOperators,
        ShiftMaster? currentShift,
        DateTime snapshotAt)
    {
        var now = DateTime.Now;
        return activeOperators
            .OrderBy(x => x.ScannedAt)
            .Select(x => new ProductionWorkOrderOperatorSnapshot
            {
                ProductionWorkOrderId = workOrderId,
                PicCardId = x.PicCardId,
                ProductionActiveOperatorId = x.Id,
                ShiftMasterId = x.ShiftMasterId ?? currentShift?.Id,
                SnapshotType = snapshotType,
                ScannedAt = x.ScannedAt,
                SnapshotAt = snapshotAt,
                CreatedAt = now
            })
            .ToList();
    }

    private static List<ProductionWorkOrderOperatorSnapshot> CreateSnapshotsFromWorkOrderOperators(
        ProductionWorkOrder order,
        ProductionOperatorSnapshotType snapshotType,
        DateTime snapshotAt)
    {
        var now = DateTime.Now;
        return order.Operators
            .Where(x => x.IsActive && x.PicCard is not null)
            .OrderBy(x => x.ScannedAt)
            .Select(x => new ProductionWorkOrderOperatorSnapshot
            {
                ProductionWorkOrderId = order.Id,
                PicCardId = x.PicCardId,
                ProductionActiveOperatorId = x.ProductionActiveOperatorId,
                ShiftMasterId = x.ShiftMasterId ?? order.ShiftMasterId,
                SnapshotType = snapshotType,
                ScannedAt = x.ScannedAt,
                SnapshotAt = snapshotAt,
                CreatedAt = now
            })
            .ToList();
    }

    private Task<PicCard?> FindActivePicCard(string? operatorCode)
    {
        var normalized = NormalizeText(operatorCode);
        if (normalized is null)
        {
            return Task.FromResult<PicCard?>(null);
        }

        return _db.PicCards.FirstOrDefaultAsync(x =>
            x.IsActive &&
            (x.CardUid == normalized || x.EmployeeNo == normalized));
    }

    private static string? NormalizeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ExtractLotNoFromScan(string? value)
    {
        var normalized = NormalizeText(value);
        if (normalized is null)
        {
            return null;
        }

        var firstWhitespaceIndex = normalized.IndexOfAny([' ', '\t', '\r', '\n']);
        if (firstWhitespaceIndex < 0)
        {
            return normalized;
        }

        var afterPrefix = normalized[(firstWhitespaceIndex + 1)..].TrimStart();
        if (afterPrefix.Length == 0)
        {
            return normalized;
        }

        return afterPrefix.Length > 10 ? afterPrefix[..10] : afterPrefix;
    }

    private static string? ExtractShiageLineNoFromScan(string? value)
    {
        var normalized = NormalizeText(value);
        if (normalized is null)
        {
            return null;
        }

        var firstWhitespaceIndex = normalized.IndexOfAny([' ', '\t', '\r', '\n']);
        if (firstWhitespaceIndex <= 0)
        {
            return null;
        }

        var prefix = normalized[..firstWhitespaceIndex].Trim().ToUpperInvariant();
        for (var index = 0; index < prefix.Length - 1; index++)
        {
            if (prefix[index] == 'L' && char.IsLetterOrDigit(prefix[index + 1]))
            {
                return prefix.Substring(index, 2);
            }
        }

        return null;
    }

    private static TimeSpan? ParseSchedule(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (TimeSpan.TryParse(value.Trim(), out var schedule))
        {
            return schedule;
        }

        throw new ArgumentException("Schedule must use HH:mm format.");
    }

    private async Task<ShiftMaster?> GetCurrentShift(DateTime? currentDateTime = null)
    {
        var now = currentDateTime ?? DateTime.Now;
        var currentTime = now.TimeOfDay;
        var shifts = await _db.ShiftMasters.AsNoTracking()
            .Where(x => x.IsActive && x.StartSchedule.HasValue && x.FinishSchedule.HasValue)
            .ToListAsync();

        return shifts
            .OrderBy(GetShiftSortIndex)
            .ThenBy(x => x.StartSchedule)
            .FirstOrDefault(x => IsTimeInShift(currentTime, x.StartSchedule!.Value, x.FinishSchedule!.Value));
    }

    private static int GetShiftSortIndex(ShiftMaster shift) => shift.ShiftCode.ToUpperInvariant() switch
    {
        "SHIFT_1" => 1,
        "SHIFT_2" => 2,
        "SHIFT_3" => 3,
        "LONG_SHIFT_1" => 4,
        "LONG_SHIFT_2" => 5,
        _ => int.MaxValue
    };

    private static bool IsTimeInShift(TimeSpan currentTime, TimeSpan start, TimeSpan finish)
    {
        if (start == finish)
        {
            return true;
        }

        return start < finish
            ? currentTime >= start && currentTime < finish
            : currentTime >= start || currentTime < finish;
    }

    private void SyncActiveOperatorsToWorkOrder(
        ProductionWorkOrder order,
        IEnumerable<ProductionActiveOperator> activeOperators,
        ShiftMaster? currentShift)
    {
        var now = DateTime.Now;
        var orderedOperators = activeOperators.OrderBy(x => x.ScannedAt).ToList();
        foreach (var activeOperator in orderedOperators)
        {
            var existingOperator = order.Operators.FirstOrDefault(x => x.IsActive && x.PicCardId == activeOperator.PicCardId);
            if (existingOperator is not null)
            {
                existingOperator.ProductionActiveOperatorId ??= activeOperator.Id;
                existingOperator.ShiftMasterId ??= currentShift?.Id;
                continue;
            }

            var workOrderOperator = new ProductionWorkOrderOperator
            {
                ProductionWorkOrderId = order.Id,
                PicCardId = activeOperator.PicCardId,
                ProductionActiveOperatorId = activeOperator.Id,
                ShiftMasterId = currentShift?.Id,
                IsActive = true,
                ScannedAt = now,
                PicCard = activeOperator.PicCard
            };
            order.Operators.Add(workOrderOperator);
            _db.ProductionWorkOrderOperators.Add(workOrderOperator);
        }

    }

    private static ActiveOperatorSummaryResponse ToActiveOperatorSummary(
        List<ProductionActiveOperator> activeOperators,
        ShiftMaster? currentShift)
    {
        return new ActiveOperatorSummaryResponse
        {
            CurrentShift = currentShift,
            HasShiftChanged = currentShift is not null &&
                activeOperators.Any(x => x.ShiftMasterId.HasValue && x.ShiftMasterId.Value != currentShift.Id),
            Operators = activeOperators.Select(ToActiveOperatorResponse).ToList()
        };
    }

    private static ProductionActiveOperatorResponse ToActiveOperatorResponse(ProductionActiveOperator activeOperator)
    {
        var pic = activeOperator.PicCard;
        return new ProductionActiveOperatorResponse
        {
            Id = activeOperator.Id,
            PicCardId = activeOperator.PicCardId,
            CardUid = pic?.CardUid ?? string.Empty,
            EmployeeNo = pic?.EmployeeNo ?? string.Empty,
            FullName = pic?.FullName ?? string.Empty,
            Department = pic?.Department ?? string.Empty,
            OperatorShift = pic?.Shift ?? string.Empty,
            ShiftMasterId = activeOperator.ShiftMasterId,
            ShiftCode = activeOperator.ShiftMaster?.ShiftCode,
            ShiftName = activeOperator.ShiftMaster?.ShiftName,
            ShiftType = activeOperator.ShiftMaster?.ShiftType,
            ScannedAt = activeOperator.ScannedAt
        };
    }

    private static CuttingListResponse ToProductionHistoryResponse(ProductionWorkOrder order)
    {
        var rpo = order.ReleaseProductionOrderDetail;
        var activeOperators = order.Operators
            .Where(x => x.IsActive && x.PicCard is not null)
            .OrderBy(x => x.ScannedAt)
            .ToList();
        List<ProductionOperatorResponse> startOperators =
            SnapshotOperatorResponses(order, ProductionOperatorSnapshotType.START, order.StartedAt);
        List<ProductionOperatorResponse> finishOperators =
            SnapshotOperatorResponses(order, ProductionOperatorSnapshotType.FINISH, order.CompletedAt);

        return new CuttingListResponse
        {
            GroupCode = order.Group?.GroupCode,
            Id = order.Id,
            LineCode = GetLineDisplay(order),
            WorkstationLine = order.LineCode,
            PlannedQty = order.TargetQty,
            PlanDate = order.PlanDate,
            Status = ProductionStatusMaster.ToCuttingListStatus(order.StatusMasterId),
            CreatedAt = order.CreatedAt,
            OrderNumber = order.OrderNumber,
            StartedAt = order.StartedAt,
            CompletedAt = order.CompletedAt,
            Operators = ToOperatorResponses(order, activeOperators),
            StartOperators = startOperators,
            FinishOperators = finishOperators,
            OperatorHistory = ToOperatorResponses(order, order.Operators.Where(x => x.PicCard is not null).OrderBy(x => x.ScannedAt)),
            LotNo = rpo?.LotNo,
            ProjectNo = rpo?.ProjectNo,
            ProjectName = rpo?.ProjectMaster?.ProjectName,
            Weight = rpo?.Weight
        };
    }

    private static List<ProductionOperatorResponse> SnapshotOperatorResponses(
        ProductionWorkOrder order,
        ProductionOperatorSnapshotType snapshotType,
        DateTime? fallbackTimestamp)
    {
        var snapshots = order.OperatorSnapshots
            .Where(x => x.SnapshotType == snapshotType && x.PicCard is not null)
            .OrderBy(x => x.ScannedAt)
            .ToList();

        if (snapshots.Count > 0)
        {
            return ToOperatorResponses(order, snapshots);
        }

        return fallbackTimestamp.HasValue
            ? ToOperatorResponses(order, OperatorsAt(order, fallbackTimestamp.Value))
            : [];
    }

    private static List<ProductionWorkOrderOperator> OperatorsAt(ProductionWorkOrder order, DateTime timestamp)
    {
        var operators = order.Operators
            .Where(x => x.PicCard is not null &&
                x.ScannedAt <= timestamp.AddSeconds(1) &&
                (!x.RemovedAt.HasValue || x.RemovedAt.Value > timestamp))
            .OrderBy(x => x.ScannedAt)
            .ToList();

        return operators.Count > 0
            ? operators
            : order.Operators.Where(x => x.IsActive && x.PicCard is not null).OrderBy(x => x.ScannedAt).ToList();
    }

    private static List<ProductionOperatorResponse> ToOperatorResponses(
        ProductionWorkOrder order,
        IEnumerable<ProductionWorkOrderOperator> operators)
    {
        return operators
            .Select(x => new ProductionOperatorResponse
            {
                Id = x.Id,
                PicCardId = x.PicCardId,
                CardUid = x.PicCard!.CardUid,
                EmployeeNo = x.PicCard.EmployeeNo,
                FullName = x.PicCard.FullName,
                Department = x.PicCard.Department,
                Shift = x.PicCard.Shift,
                WorkShiftCode = x.ShiftMaster?.ShiftCode ?? order.ShiftMaster?.ShiftCode,
                WorkShiftName = x.ShiftMaster?.ShiftName ?? order.ShiftMaster?.ShiftName,
                WorkShiftType = x.ShiftMaster?.ShiftType ?? order.ShiftMaster?.ShiftType,
                ScannedAt = x.ScannedAt,
                RemovedAt = x.RemovedAt
            })
            .ToList();
    }

    private static string GetLineDisplay(ProductionWorkOrder order)
    {
        var lineNo = NormalizeText(order.AreaMaster?.AreaCode);
        var lineName = NormalizeText(order.AreaMaster?.AreaName);
        if (lineNo is null)
        {
            return order.LineCode;
        }

        return lineName is null || string.Equals(lineNo, lineName, StringComparison.OrdinalIgnoreCase)
            ? lineNo
            : $"{lineNo} - {lineName}";
    }

    private static List<ProductionOperatorResponse> ToOperatorResponses(
        ProductionWorkOrder order,
        IEnumerable<ProductionWorkOrderOperatorSnapshot> snapshots)
    {
        return snapshots
            .Select(x => new ProductionOperatorResponse
            {
                Id = x.Id,
                PicCardId = x.PicCardId,
                CardUid = x.PicCard!.CardUid,
                EmployeeNo = x.PicCard.EmployeeNo,
                FullName = x.PicCard.FullName,
                Department = x.PicCard.Department,
                Shift = x.PicCard.Shift,
                WorkShiftCode = x.ShiftMaster?.ShiftCode ?? order.ShiftMaster?.ShiftCode,
                WorkShiftName = x.ShiftMaster?.ShiftName ?? order.ShiftMaster?.ShiftName,
                WorkShiftType = x.ShiftMaster?.ShiftType ?? order.ShiftMaster?.ShiftType,
                ScannedAt = x.ScannedAt
            })
            .ToList();
    }

    private static ProductionWorkOrderResponse ToResponse(ProductionWorkOrder order)
    {
        var activeOperators = order.Operators
            .Where(x => x.IsActive)
            .OrderBy(x => x.ScannedAt)
            .ToList();
        var primaryOperator = activeOperators.FirstOrDefault()?.PicCard;
        var rpo = order.ReleaseProductionOrderDetail;

        return new ProductionWorkOrderResponse
        {
            Id = order.Id,
            OrderNumber = order.OrderNumber,
            GroupId = order.GroupId,
            GroupCode = order.Group?.GroupCode,
            PicCardId = primaryOperator?.Id,
            PicName = primaryOperator?.FullName,
            EmployeeNo = primaryOperator?.EmployeeNo,
            OperatorShift = primaryOperator?.Shift,
            OperatorDepartment = primaryOperator?.Department,
            WorkShiftCode = order.ShiftMaster?.ShiftCode,
            WorkShiftName = order.ShiftMaster?.ShiftName,
            WorkShiftType = order.ShiftMaster?.ShiftType,
            AreaMasterId = order.AreaMasterId,
            AreaCode = order.AreaMaster?.AreaCode,
            AreaName = order.AreaMaster?.AreaName,
            ParentLineId = order.AreaMaster?.ParentLineId,
            ParentLineName = order.AreaMaster?.ParentLineName,
            Operators = activeOperators
                .Where(x => x.PicCard is not null)
                .Select(x => new ProductionOperatorResponse
                {
                    Id = x.Id,
                    PicCardId = x.PicCardId,
                    CardUid = x.PicCard!.CardUid,
                    EmployeeNo = x.PicCard.EmployeeNo,
                    FullName = x.PicCard.FullName,
                    Department = x.PicCard.Department,
                    Shift = x.PicCard.Shift,
                    WorkShiftCode = x.ShiftMaster?.ShiftCode ?? order.ShiftMaster?.ShiftCode,
                    WorkShiftName = x.ShiftMaster?.ShiftName ?? order.ShiftMaster?.ShiftName,
                    WorkShiftType = x.ShiftMaster?.ShiftType ?? order.ShiftMaster?.ShiftType,
                    ScannedAt = x.ScannedAt
                })
                .ToList(),
            LineCode = order.LineCode,
            ActualQty = order.CompletedAt.HasValue ? order.ActualQty : 0,
            RejectQty = order.CompletedAt.HasValue ? order.RejectQty : 0,
            Status = order.Status,
            PlanDate = order.PlanDate,
            StartedAt = order.StartedAt,
            CompletedAt = order.CompletedAt,
            UpdatedAt = order.UpdatedAt,
            LotNo = rpo?.LotNo,
            ProjectNo = rpo?.ProjectNo,
            Weight = rpo?.Weight
        };
    }

    private static ProductionDashboardWorkOrderResponse ToDashboardResponse(ProductionWorkOrder order)
    {
        var rpo = order.ReleaseProductionOrderDetail;

        return new ProductionDashboardWorkOrderResponse
        {
            Id = order.Id,
            ProjectNo = rpo?.ProjectNo,
            OrderNo = rpo?.OrderNo ?? order.OrderNumber,
            LotNo = rpo?.LotNo,
            Line = order.LineCode,
            Weight = rpo?.Weight,
            Status = order.Status
        };
    }
}

using ClosedXML.Excel;
using ProductionControl.Domain.Production;

namespace ProductionControl.WebAPI.Reports;

public sealed class RemainingHistoryExcelExporter
{
    public byte[] Export(IReadOnlyList<ProductionActivityLog> logs, DateTime? startDate, DateTime? endDate, string? search, ProductionWorkOrderStatus? status)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Remaining History");
        sheet.ShowGridLines = false;
        sheet.Style.Font.FontName = "Aptos";
        sheet.Range("A1:G1").Merge().Value = "PT YKK AP INDONESIA - REMAINING HISTORY";
        sheet.Range("A1:G1").Style.Fill.BackgroundColor = XLColor.FromHtml("#073B73");
        sheet.Range("A1:G1").Style.Font.FontColor = XLColor.White;
        sheet.Range("A1:G1").Style.Font.Bold = true;
        sheet.Row(1).Height = 26;
        sheet.Range("A2:G2").Merge().Value = $"Period: {startDate?.ToString("yyyy-MM-dd") ?? "All"} to {endDate?.ToString("yyyy-MM-dd") ?? "All"} | Status: {status?.ToString().Replace('_', ' ') ?? "All"} | Search: {search?.Trim() ?? "All"}";
        string[] headers = ["Order No", "Lot No", "Project No", "Reason", "Remaining At", "User", "Current Status"];
        for (var i = 0; i < headers.Length; i++) sheet.Cell(4, i + 1).Value = headers[i];
        var header = sheet.Range("A4:G4");
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#0799C9");
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Font.Bold = true;
        for (var i = 0; i < logs.Count; i++)
        {
            var row = i + 5;
            var log = logs[i];
            sheet.Cell(row, 1).Value = log.ProductionWorkOrder?.OrderNumber ?? "";
            sheet.Cell(row, 2).Value = log.ProductionWorkOrder?.ReleaseProductionOrderDetail?.LotNo ?? "";
            sheet.Cell(row, 3).Value = log.ProductionWorkOrder?.ReleaseProductionOrderDetail?.ProjectNo ?? "";
            sheet.Cell(row, 4).Value = log.Remarks ?? "";
            sheet.Cell(row, 5).Value = log.CreatedAt;
            sheet.Cell(row, 5).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
            sheet.Cell(row, 6).Value = log.User?.FullName ?? log.User?.Username ?? "";
            sheet.Cell(row, 7).Value = log.ProductionWorkOrder?.Status.ToString().Replace('_', ' ') ?? "";
        }
        sheet.Columns().AdjustToContents();
        sheet.Column(4).Width = Math.Min(60, Math.Max(20, sheet.Column(4).Width));
        sheet.Column(4).Style.Alignment.WrapText = true;
        sheet.SheetView.FreezeRows(4);
        sheet.Range(4, 1, Math.Max(4, logs.Count + 4), 7).SetAutoFilter();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using AgriDrone.Modules.Surveys.Application.Features.Reports;

namespace AgriDrone.Api.Reporting;

internal static class RevenueWorkbook
{
    private const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private const int StyleDefault = 0;
    private const int StyleTitle = 1;
    private const int StyleMetaLabel = 2;
    private const int StyleMetaLabelRight = 3;
    private const int StyleMetaValue = 4;
    private const int StyleNotePlain = 5;
    private const int StyleHeaderCenter = 6;
    private const int StyleHeaderLeft = 7;
    private const int StyleHeaderRight = 8;
    private const int StyleTextLeft = 9;
    private const int StyleTextCenter = 10;
    private const int StyleNoteCell = 11;
    private const int StyleNumber = 12;
    private const int StyleNumberBold = 13;
    private const int StyleTotalLabel = 14;
    private const int StyleTotalNote = 15;
    private const int StyleTotalNumber = 16;

    private readonly record struct CellSpec(object? Value, int Style);

    public static byte[] Create(MonthlyFinancialReport report)
    {
        var includeMonthlySheet = report.MonthlyBreakdown is { Count: > 1 };
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            var sheet4ContentType = includeMonthlySheet
                ? "\n                  <Override PartName=\"/xl/worksheets/sheet4.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                : string.Empty;
            Add(zip, "[Content_Types].xml",
                $"""
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/worksheets/sheet3.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>{sheet4ContentType}
                </Types>
                """);

            Add(zip, "_rels/.rels",
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);

            var sheet4Entry = includeMonthlySheet
                ? "\n                    <sheet name=\"Chi tiết theo tháng\" sheetId=\"4\" r:id=\"rId5\"/>"
                : string.Empty;
            Add(zip, "xl/workbook.xml",
                $"""
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="Tổng quan" sheetId="1" r:id="rId1"/>
                    <sheet name="Chi tiết đơn hàng" sheetId="2" r:id="rId2"/>
                    <sheet name="Phụ lục định giá" sheetId="3" r:id="rId3"/>{sheet4Entry}
                  </sheets>
                </workbook>
                """);

            var sheet4Rel = includeMonthlySheet
                ? "\n                  <Relationship Id=\"rId5\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet4.xml\"/>"
                : string.Empty;
            Add(zip, "xl/_rels/workbook.xml.rels",
                $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                  <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>
                  <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>{sheet4Rel}
                </Relationships>
                """);

            Add(zip, "xl/styles.xml", BuildStylesXml());

            WriteSummarySheet(zip, report);
            WriteOrderDetailsSheet(zip, report);
            WritePricingAppendixSheet(zip, report);
            if (includeMonthlySheet)
            {
                WriteMonthlyBreakdownSheet(zip, report);
            }
        }

        return stream.ToArray();
    }

    private static void WriteSummarySheet(ZipArchive zip, MonthlyFinancialReport report)
    {
        using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var xml = CreateXmlWriter(output);

        xml.WriteStartElement("worksheet", Ns);
        WriteColumns(xml, [22d, 30d, 58d, 20d]);
        xml.WriteStartElement("sheetData");

        var (periodTitleUpper, periodMetaLabel) = FormatPeriodLabels(report);
        var serviceLabel = report.Service switch
        {
            "MAP" => "MAP (Chỉ bay bản đồ)",
            "COMBO" => "COMBO (Bản đồ + Sức khỏe cây)",
            _ => "Tất cả (MAP & COMBO)"
        };
        var generatedLocal = report.GeneratedAt.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        WriteRow(xml, 1, 24, [new($"BÁO CÁO TÀI CHÍNH & DÒNG TIỀN {periodTitleUpper}", StyleTitle)]);
        WriteRow(xml, 2, 19, [
            new("Kỳ báo cáo:", StyleMetaLabel),
            new(periodMetaLabel, StyleMetaValue),
            new("Dịch vụ lọc:", StyleMetaLabelRight),
            new(serviceLabel, StyleMetaValue)
        ]);
        WriteRow(xml, 3, 19, [
            new("Ngày xuất:", StyleMetaLabel),
            new(generatedLocal, StyleMetaValue),
            new("Đơn vị tính:", StyleMetaLabelRight),
            new("VNĐ", StyleMetaValue)
        ]);

        WriteRow(xml, 5, 24, [
            new("Hạng mục", StyleHeaderLeft),
            new("Chỉ tiêu", StyleHeaderLeft),
            new("Diễn giải", StyleHeaderLeft),
            new("Số tiền / Giá trị", StyleHeaderRight)
        ]);

        var unpricedOrInProgress = report.Lines.Count(x => !x.PublishedInPeriod);
        var refundObligations = report.RefundableExcess + report.RefundPayable;
        var summaryRows = new List<(string Group, string Metric, string Description, decimal Value, bool IsTotal)>
        {
            ("1. Doanh thu", "Giá trị dịch vụ đã công bố", "Tổng hóa đơn các đơn hoàn tất và công bố kết quả trong kỳ", report.PublishedServiceValue, false),
            ("1. Doanh thu", "Hoàn tiền giảm trừ doanh thu", "Hoàn tiền khiếu nại chất lượng / lỗi dịch vụ phát sinh trong kỳ", NegateIfPositive(report.CompletedRefunds), false),
            ("1. Doanh thu", "Doanh thu thuần", "Tính bằng: Giá trị dịch vụ đã công bố trừ Hoàn tiền giảm trừ", report.NetRevenue, true),

            ("2. Dòng tiền", "Tổng tiền thực thu", "Tiền cọc và tiền thanh toán khách thực chuyển vào trong kỳ", report.CashReceipts, false),
            ("2. Dòng tiền", "Tổng tiền thực hoàn", "Tiền đã chuyển hoàn trả thực tế cho khách trong kỳ", NegateIfPositive(report.CashRefunds), false),
            ("2. Dòng tiền", "Dòng tiền thuần", "Tính bằng: Tổng tiền thực thu trừ Tổng tiền thực hoàn", report.NetCash, true),

            ("3. Công nợ & Số dư", "Tiền cọc đang giữ", "Đã thu tiền nhưng đơn chưa công bố kết quả (chưa tính doanh thu)", report.DepositsHeld, false),
            ("3. Công nợ & Số dư", "Còn phải thu khách hàng", "Đơn đã có giá nhưng khách chưa thanh toán đủ phần còn lại", report.OutstandingBalances, false),
            ("3. Công nợ & Số dư", "Nghĩa vụ chờ hoàn trả", "Khoản thu dư hoặc hoàn tiền đã duyệt nhưng chưa chi trả", refundObligations, false),
            ("3. Công nợ & Số dư", "Phí giữ lại do hủy đơn", "Khoản tiền giữ lại khi hủy đơn theo chính sách", report.CancellationRetention, false),

            ("4. Số lượng đơn", "Đơn đã công bố kết quả", "Số đơn đủ điều kiện ghi nhận doanh thu trong kỳ", report.PublishedOrders, false),
            ("4. Số lượng đơn", "Đơn chưa công bố / đang xử lý", "Đơn đang bay, giữ cọc hoặc chờ chốt giá cuối", unpricedOrInProgress, false),
            ("4. Số lượng đơn", "Đơn cần đối soát", "Đơn có giao dịch thanh toán cần kiểm tra đối soát", report.ReconciliationOrders, false)
        };

        if (report.OperatingCosts is { } costs)
        {
            var isServiceFiltered = !string.IsNullOrWhiteSpace(report.Service);
            var usesMultiConfig = costs.UsesMultipleConfigVersions;
            var commissionPercent = (costs.ManagerCommissionRate * 100m).ToString("0.##", CultureInfo.InvariantCulture);
            var configLabel = usesMultiConfig
                ? "cấu hình từng tháng"
                : costs.PricingConfigVersion > 0
                    ? $"cấu hình v{costs.PricingConfigVersion}"
                    : "cấu hình mặc định";
            var marginNote = costs.EstimatedNetProfitMarginPercent is decimal margin
                ? $" (Biên lợi nhuận ước tính: {margin.ToString("0.#", CultureInfo.InvariantCulture)}%)"
                : string.Empty;

            if (!isServiceFiltered)
            {
                var fixedMetricTitle = costs.PeriodMonthCount > 1
                    ? $"Định phí cố định ({costs.PeriodMonthCount} tháng)"
                    : "Định phí cố định tháng";
                var fixedPerMonth = costs.FixedCostPerMonth > 0m
                    ? costs.FixedCostPerMonth
                    : costs.MonthlyFixedCost / Math.Max(1, costs.PeriodMonthCount);
                var fixedDescription = usesMultiConfig
                    ? $"Hạ tầng, khấu hao thiết bị & phần mềm ({costs.PeriodMonthCount} tháng hoạt động, theo cấu hình từng tháng)"
                    : costs.PeriodMonthCount > 1
                        ? $"Hạ tầng, khấu hao thiết bị & phần mềm ({costs.PeriodMonthCount} tháng × {FormatMoney(fixedPerMonth)}đ theo {configLabel})"
                        : costs.PeriodMonthCount == 0
                            ? "Chưa phát sinh tháng hoạt động trong kỳ báo cáo"
                            : $"Hạ tầng, khấu hao thiết bị & phần mềm theo {configLabel}";

                summaryRows.Add((
                    "5. Chi phí & Lãi/lỗ",
                    fixedMetricTitle,
                    fixedDescription,
                    NegateIfPositive(costs.MonthlyFixedCost),
                    false));
            }

            summaryRows.Add((
                "5. Chi phí & Lãi/lỗ",
                usesMultiConfig ? "Tiền công Manager ước tính" : $"Tiền công Manager ước tính ({commissionPercent}%)",
                usesMultiConfig
                    ? $"Tính theo cấu hình từng tháng trên doanh thu dịch vụ thuần {FormatMoney(costs.PureServiceNetRevenue)}đ (không gồm phí di chuyển)"
                    : $"Tính {commissionPercent}% trên doanh thu dịch vụ thuần {FormatMoney(costs.PureServiceNetRevenue)}đ (không gồm phí di chuyển)",
                NegateIfPositive(costs.EstimatedManagerCommission),
                false));
            summaryRows.Add((
                "5. Chi phí & Lãi/lỗ",
                "Chi phí di chuyển & xăng nội khu",
                usesMultiConfig
                    ? $"Phí di chuyển T(d) ({FormatMoney(costs.PublishedTravelFees)}đ) + xăng nội khu ({costs.LocalPublishedOrderCount} đơn, theo cấu hình từng tháng)"
                    : $"Phí di chuyển T(d) ({FormatMoney(costs.PublishedTravelFees)}đ) + xăng nội khu ({costs.LocalPublishedOrderCount} đơn × {FormatMoney(costs.LocalCarFuelAllowance)}đ)",
                NegateIfPositive(costs.EstimatedTravelAndLocalAllowance),
                false));
            summaryRows.Add((
                "5. Chi phí & Lãi/lỗ",
                $"Dự phòng bay lại ({costs.PublishedFlightCount} lượt)",
                usesMultiConfig
                    ? "Tính theo cấu hình từng tháng (MAP = 1 lượt, COMBO = 2 lượt)"
                    : $"Tính {FormatMoney(costs.ReflightReservePerFlight)}đ / lượt bay (MAP = 1 lượt, COMBO = 2 lượt)",
                NegateIfPositive(costs.EstimatedReflightReserve),
                false));
            summaryRows.Add((
                "5. Chi phí & Lãi/lỗ",
                isServiceFiltered ? "Tổng chi phí trực tiếp ước tính" : "Tổng chi phí vận hành ước tính",
                isServiceFiltered
                    ? "Tổng tiền công Manager, chi phí di chuyển và dự phòng bay lại (chưa gồm định phí chung)"
                    : "Tổng định phí, tiền công Manager, chi phí di chuyển và dự phòng bay lại",
                NegateIfPositive(costs.TotalOperatingCosts),
                true));
            summaryRows.Add((
                "5. Chi phí & Lãi/lỗ",
                isServiceFiltered ? "Lãi trước định phí" : "Lợi nhuận ròng ước tính",
                isServiceFiltered
                    ? $"Tính bằng: Doanh thu thuần + Phí giữ lại hủy đơn − Tổng chi phí trực tiếp{marginNote}"
                    : $"Tính bằng: Doanh thu thuần + Phí giữ lại hủy đơn − Tổng chi phí vận hành{marginNote}",
                costs.EstimatedNetProfit,
                true));
        }

        var rowIndex = 6;
        foreach (var item in summaryRows)
        {
            WriteRow(xml, rowIndex++, item.IsTotal ? 23 : 21, [
                new(item.Group, item.IsTotal ? StyleTotalLabel : StyleTextLeft),
                new(item.Metric, item.IsTotal ? StyleTotalLabel : StyleTextLeft),
                new(item.Description, item.IsTotal ? StyleTotalNote : StyleNoteCell),
                new(item.Value, item.IsTotal ? StyleTotalNumber : StyleNumber)
            ]);
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteOrderDetailsSheet(ZipArchive zip, MonthlyFinancialReport report)
    {
        using var output = zip.CreateEntry("xl/worksheets/sheet2.xml").Open();
        using var xml = CreateXmlWriter(output);

        xml.WriteStartElement("worksheet", Ns);
        WriteFrozenPane(xml, xSplit: 4, ySplit: 4, topLeftCell: "E5");
        WriteColumns(xml, [6d, 13d, 16d, 22d, 26d, 17d, 11d, 18d, 17d, 15d, 17d, 16d, 15d, 17d, 15d, 15d, 36d]);
        xml.WriteStartElement("sheetData");

        var (periodTitleUpper, _) = FormatPeriodLabels(report);
        WriteRow(xml, 1, 24, [new($"CHI TIẾT DOANH THU & DÒNG TIỀN THEO ĐƠN HÀNG ({periodTitleUpper})", StyleTitle)]);
        WriteRow(xml, 2, 18, [new("Đơn vị tính: VNĐ", StyleNotePlain)]);

        WriteRow(xml, 4, 26, [
            new("STT", StyleHeaderCenter),
            new("Ngày tạo", StyleHeaderCenter),
            new("Mã đơn", StyleHeaderCenter),
            new("Chủ vườn", StyleHeaderCenter),
            new("Nông trại", StyleHeaderCenter),
            new("Loại đơn", StyleHeaderCenter),
            new("Dịch vụ", StyleHeaderCenter),
            new("Trạng thái kỳ này", StyleHeaderCenter),
            new("Giá trị DV công bố", StyleHeaderCenter),
            new("Hoàn giảm trừ", StyleHeaderCenter),
            new("Doanh thu thuần", StyleHeaderCenter),
            new("Tiền thực thu", StyleHeaderCenter),
            new("Tiền thực hoàn", StyleHeaderCenter),
            new("Dòng tiền thuần", StyleHeaderCenter),
            new("Cọc đang giữ", StyleHeaderCenter),
            new("Còn phải thu", StyleHeaderCenter),
            new("Ghi chú", StyleHeaderCenter)
        ]);

        var rowIndex = 5;
        var stt = 1;
        foreach (var line in report.Lines)
        {
            var createdText = line.OrderCreatedAt?.ToOffset(VietnamOffset).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "-";
            var netCashLine = line.CashReceipts - line.CashRefunds;

            WriteRow(xml, rowIndex++, 21, [
                new(stt++, StyleTextCenter),
                new(createdText, StyleTextCenter),
                new(line.OrderNumber, StyleTextCenter),
                new(OrDash(line.OwnerName), StyleTextLeft),
                new(OrDash(line.FarmName), StyleTextLeft),
                new(FormatRequestKind(line.RequestKind, line.IsLegacy), StyleTextCenter),
                new(line.Service, StyleTextCenter),
                new(FormatPeriodStatus(line), StyleTextLeft),
                new(line.PublishedServiceValue, StyleNumber),
                new(NegateIfPositive(line.CompletedRefunds), StyleNumber),
                new(line.NetRevenue, StyleNumberBold),
                new(line.CashReceipts, StyleNumber),
                new(NegateIfPositive(line.CashRefunds), StyleNumber),
                new(netCashLine, StyleNumberBold),
                new(line.DepositsHeld, StyleNumber),
                new(line.OutstandingBalance, StyleNumber),
                new(BuildLineNote(line), StyleNoteCell)
            ]);
        }

        var lastFilterRow = Math.Max(4, rowIndex - 1);
        WriteRow(xml, rowIndex, 24, [
            new("", StyleTotalLabel),
            new("", StyleTotalLabel),
            new("", StyleTotalLabel),
            new("TỔNG CỘNG", StyleTotalLabel),
            new("", StyleTotalLabel),
            new("", StyleTotalLabel),
            new("", StyleTotalLabel),
            new("", StyleTotalLabel),
            new(report.PublishedServiceValue, StyleTotalNumber),
            new(NegateIfPositive(report.CompletedRefunds), StyleTotalNumber),
            new(report.NetRevenue, StyleTotalNumber),
            new(report.CashReceipts, StyleTotalNumber),
            new(NegateIfPositive(report.CashRefunds), StyleTotalNumber),
            new(report.NetCash, StyleTotalNumber),
            new(report.DepositsHeld, StyleTotalNumber),
            new(report.OutstandingBalances, StyleTotalNumber),
            new("", StyleTotalLabel)
        ]);

        xml.WriteEndElement();
        WriteAutoFilter(xml, $"A4:Q{lastFilterRow}");
        xml.WriteEndElement();
    }

    private static void WritePricingAppendixSheet(ZipArchive zip, MonthlyFinancialReport report)
    {
        using var output = zip.CreateEntry("xl/worksheets/sheet3.xml").Open();
        using var xml = CreateXmlWriter(output);

        xml.WriteStartElement("worksheet", Ns);
        WriteFrozenPane(xml, xSplit: 3, ySplit: 4, topLeftCell: "D5");
        WriteColumns(xml, [16d, 22d, 26d, 17d, 10d, 34d, 14d, 16d, 16d, 14d, 16d, 16d, 13d, 38d]);
        xml.WriteStartElement("sheetData");

        WriteRow(xml, 1, 24, [new("PHỤ LỤC ĐỊNH GIÁ THEO TRỤ & THÔNG TIN ĐỐI SOÁT", StyleTitle)]);
        WriteRow(xml, 2, 18, [
            new($"Công thức: {report.FormulaVersion} | Mã kiểm chứng: {report.ReportFingerprint}", StyleNotePlain)
        ]);

        WriteRow(xml, 4, 25, [
            new("Mã đơn", StyleHeaderCenter),
            new("Chủ vườn", StyleHeaderCenter),
            new("Nông trại", StyleHeaderCenter),
            new("Loại đơn", StyleHeaderCenter),
            new("Dịch vụ", StyleHeaderCenter),
            new("Tên gói chi tiết", StyleHeaderCenter),
            new("Số trụ Bản đồ", StyleHeaderCenter),
            new("Đơn giá Bản đồ", StyleHeaderCenter),
            new("Tiền Bản đồ", StyleHeaderCenter),
            new("Số trụ SK Cây", StyleHeaderCenter),
            new("Đơn giá SK Cây", StyleHeaderCenter),
            new("Tiền SK Cây", StyleHeaderCenter),
            new("Cần đối soát", StyleHeaderCenter),
            new("Mã hệ thống (OrderId)", StyleHeaderCenter)
        ]);

        var rowIndex = 5;
        foreach (var line in report.Lines)
        {
            var effectiveMapRate = line.MappingPricePerPole ?? (line.Service == "MAP" ? line.PricePerPole : null);
            var effectiveMapSubtotal = line.MappingSubtotal ?? (line.Service == "MAP" && line.MappingPoleCount.HasValue && effectiveMapRate.HasValue
                ? line.MappingPoleCount.Value * effectiveMapRate.Value
                : null);

            WriteRow(xml, rowIndex++, 21, [
                new(line.OrderNumber, StyleTextCenter),
                new(OrDash(line.OwnerName), StyleTextLeft),
                new(OrDash(line.FarmName), StyleTextLeft),
                new(FormatRequestKind(line.RequestKind, line.IsLegacy), StyleTextCenter),
                new(line.Service, StyleTextCenter),
                new(OrDash(line.ServiceName), StyleTextLeft),
                NullableIntCell(line.MappingPoleCount),
                NullableMoneyCell(effectiveMapRate),
                NullableMoneyCell(effectiveMapSubtotal),
                NullableIntCell(line.PlantHealthPoleCount),
                NullableMoneyCell(line.PlantHealthPricePerPole),
                NullableMoneyCell(line.PlantHealthSubtotal),
                new(line.NeedsReconciliation ? "Có" : "Không", StyleTextCenter),
                new(line.OrderId.ToString(), StyleNoteCell)
            ]);
        }

        var lastFilterRow = Math.Max(4, rowIndex - 1);
        xml.WriteEndElement();
        WriteAutoFilter(xml, $"A4:N{lastFilterRow}");
        xml.WriteEndElement();
    }

    private static void WriteMonthlyBreakdownSheet(ZipArchive zip, MonthlyFinancialReport report)
    {
        var items = report.MonthlyBreakdown ?? [];
        var isServiceFiltered = !string.IsNullOrWhiteSpace(report.Service);
        using var output = zip.CreateEntry("xl/worksheets/sheet4.xml").Open();
        using var xml = CreateXmlWriter(output);

        xml.WriteStartElement("worksheet", Ns);
        WriteFrozenPane(xml, xSplit: 1, ySplit: 4, topLeftCell: "B5");
        WriteColumns(xml, isServiceFiltered
            ? [13d, 11d, 17d, 15d, 17d, 16d, 15d, 16d, 15d, 16d, 17d, 15d, 17d, 18d]
            : [13d, 11d, 17d, 15d, 17d, 16d, 15d, 16d, 15d, 16d, 16d, 17d, 15d, 17d, 18d]);
        xml.WriteStartElement("sheetData");

        var (periodTitleUpper, _) = FormatPeriodLabels(report);
        WriteRow(xml, 1, 24, [new($"TỔNG HỢP DOANH THU, DÒNG TIỀN, CHI PHÍ & LÃI/LỖ THEO TỪNG THÁNG ({periodTitleUpper})", StyleTitle)]);
        WriteRow(xml, 2, 18, [new("Đơn vị tính: VNĐ (Múi giờ UTC+7)", StyleNotePlain)]);

        var headerCells = new List<CellSpec>
        {
            new("Tháng", StyleHeaderCenter),
            new("Đơn công bố", StyleHeaderCenter),
            new("Giá trị DV công bố", StyleHeaderCenter),
            new("Hoàn giảm trừ", StyleHeaderCenter),
            new("Doanh thu thuần", StyleHeaderCenter),
            new("Tiền thực thu", StyleHeaderCenter),
            new("Tiền thực hoàn", StyleHeaderCenter),
            new("Dòng tiền thuần", StyleHeaderCenter),
            new("Giữ phí hủy", StyleHeaderCenter)
        };
        if (!isServiceFiltered)
        {
            headerCells.Add(new("Định phí tháng", StyleHeaderCenter));
        }

        headerCells.Add(new("Công Manager", StyleHeaderCenter));
        headerCells.Add(new("Di chuyển & xăng", StyleHeaderCenter));
        headerCells.Add(new("Dự phòng bay lại", StyleHeaderCenter));
        headerCells.Add(new(isServiceFiltered ? "Tổng chi phí trực tiếp" : "Tổng chi phí", StyleHeaderCenter));
        headerCells.Add(new(isServiceFiltered ? "Lãi trước định phí" : "Lợi nhuận ròng", StyleHeaderCenter));
        WriteRow(xml, 4, 26, headerCells.ToArray());

        var rowIndex = 5;
        foreach (var item in items)
        {
            var rowCells = new List<CellSpec>
            {
                new($"{item.Month:D2}/{item.Year:D4}", StyleTextCenter),
                new(item.PublishedOrders, StyleNumber),
                new(item.PublishedServiceValue, StyleNumber),
                new(NegateIfPositive(item.CompletedRefunds), StyleNumber),
                new(item.NetRevenue, StyleNumberBold),
                new(item.CashReceipts, StyleNumber),
                new(NegateIfPositive(item.CashRefunds), StyleNumber),
                new(item.NetCash, StyleNumberBold),
                new(item.CancellationRetention, StyleNumber)
            };
            if (!isServiceFiltered)
            {
                rowCells.Add(new(NegateIfPositive(item.MonthlyFixedCost), StyleNumber));
            }

            rowCells.Add(new(NegateIfPositive(item.EstimatedManagerCommission), StyleNumber));
            rowCells.Add(new(NegateIfPositive(item.EstimatedTravelAndLocalAllowance), StyleNumber));
            rowCells.Add(new(NegateIfPositive(item.EstimatedReflightReserve), StyleNumber));
            rowCells.Add(new(NegateIfPositive(item.TotalOperatingCosts), StyleNumberBold));
            rowCells.Add(new(item.EstimatedNetProfit, StyleNumberBold));
            WriteRow(xml, rowIndex++, 21, rowCells.ToArray());
        }

        var lastFilterRow = Math.Max(4, rowIndex - 1);
        var totalCells = new List<CellSpec>
        {
            new("TỔNG CỘNG", StyleTotalLabel),
            new(items.Sum(x => x.PublishedOrders), StyleTotalNumber),
            new(items.Sum(x => x.PublishedServiceValue), StyleTotalNumber),
            new(NegateIfPositive(items.Sum(x => x.CompletedRefunds)), StyleTotalNumber),
            new(items.Sum(x => x.NetRevenue), StyleTotalNumber),
            new(items.Sum(x => x.CashReceipts), StyleTotalNumber),
            new(NegateIfPositive(items.Sum(x => x.CashRefunds)), StyleTotalNumber),
            new(items.Sum(x => x.NetCash), StyleTotalNumber),
            new(items.Sum(x => x.CancellationRetention), StyleTotalNumber)
        };
        if (!isServiceFiltered)
        {
            totalCells.Add(new(NegateIfPositive(items.Sum(x => x.MonthlyFixedCost)), StyleTotalNumber));
        }

        totalCells.Add(new(NegateIfPositive(items.Sum(x => x.EstimatedManagerCommission)), StyleTotalNumber));
        totalCells.Add(new(NegateIfPositive(items.Sum(x => x.EstimatedTravelAndLocalAllowance)), StyleTotalNumber));
        totalCells.Add(new(NegateIfPositive(items.Sum(x => x.EstimatedReflightReserve)), StyleTotalNumber));
        totalCells.Add(new(NegateIfPositive(items.Sum(x => x.TotalOperatingCosts)), StyleTotalNumber));
        totalCells.Add(new(items.Sum(x => x.EstimatedNetProfit), StyleTotalNumber));
        WriteRow(xml, rowIndex, 24, totalCells.ToArray());

        xml.WriteEndElement();
        WriteAutoFilter(xml, isServiceFiltered ? $"A4:N{lastFilterRow}" : $"A4:O{lastFilterRow}");
        xml.WriteEndElement();
    }

    private static (string TitleUpper, string MetaLabel) FormatPeriodLabels(MonthlyFinancialReport report) =>
        report.PeriodType switch
        {
            FinancialReportPeriod.TypeQuarter => (
                $"QUÝ {report.Quarter ?? 1}/{report.Year:D4}",
                $"Quý {report.Quarter ?? 1}/{report.Year:D4} (Tháng {((((report.Quarter ?? 1) - 1) * 3) + 1):D2}–{((report.Quarter ?? 1) * 3):D2}, Múi giờ UTC+7)"),
            FinancialReportPeriod.TypeYear => (
                $"NĂM {report.Year:D4}",
                $"Năm {report.Year:D4} (Tháng 01–12, Múi giờ UTC+7)"),
            _ => (
                $"THÁNG {report.Month:D2}/{report.Year:D4}",
                $"{report.Month:D2}/{report.Year:D4} (Múi giờ UTC+7)")
        };

    private static CellSpec NullableIntCell(int? value) =>
        value.HasValue ? new(value.Value, StyleNumber) : new("-", StyleTextCenter);

    private static CellSpec NullableMoneyCell(decimal? value) =>
        value.HasValue ? new(value.Value, StyleNumber) : new("-", StyleTextCenter);

    private static decimal NegateIfPositive(decimal amount) => amount > 0m ? -amount : 0m;

    private static string OrDash(string? text) => string.IsNullOrWhiteSpace(text) ? "-" : text;

    private static string FormatRequestKind(string? requestKind, bool isLegacy) => requestKind switch
    {
        "FIRST" or "NEW_CUSTOMER" or "EXISTING_TENANT_NEW_FARM" => "Khảo sát lần đầu",
        "FOLLOW_UP" or "EXISTING_FARM_SURVEY" => "Khảo sát định kỳ",
        _ => isLegacy ? "Hệ cũ (Legacy)" : "-"
    };

    private static string FormatPeriodStatus(FinancialReportLine line)
    {
        if (line.NeedsReconciliation) return "Cần đối soát";
        if (line.PublishedInPeriod) return "Đã công bố KQ";
        if (line.DepositsHeld > 0m) return "Đang giữ cọc";
        if (line.Unpriced) return "Chưa chốt giá";
        if (line.OutstandingBalance > 0m) return "Chờ thanh toán";
        if (line.CompletedRefunds > 0m || line.CashRefunds > 0m) return "Phát sinh hoàn tiền";
        if (line.CancellationRetention > 0m) return "Hủy đơn (Giữ phí)";
        return "Phát sinh trong kỳ";
    }

    private static string BuildLineNote(FinancialReportLine line)
    {
        var notes = new List<string>(3);
        if (line.NeedsReconciliation)
            notes.Add("Cần kiểm tra đối soát");
        if (line.ComplaintRefunds > 0m)
            notes.Add($"Hoàn {FormatMoney(line.ComplaintRefunds)}đ khiếu nại chất lượng");
        else if (line.CompletedRefunds > 0m)
            notes.Add($"Hoàn giảm trừ {FormatMoney(line.CompletedRefunds)}đ");

        if (line.CancellationRetention > 0m)
            notes.Add($"Giữ phí hủy đơn {FormatMoney(line.CancellationRetention)}đ");
        if (line.RefundPayable > 0m)
            notes.Add($"Chờ chi hoàn {FormatMoney(line.RefundPayable)}đ");

        if (notes.Count == 0)
        {
            if (line.PublishedInPeriod && line.OutstandingBalance == 0m)
                notes.Add("Đã thu đủ & hoàn tất");
            else if (line.OutstandingBalance > 0m)
                notes.Add($"Còn phải thu {FormatMoney(line.OutstandingBalance)}đ");
            else if (line.DepositsHeld > 0m)
                notes.Add("Mới thu cọc, chưa công bố kết quả");
        }

        return notes.Count == 0 ? "-" : string.Join("; ", notes);
    }

    private static string FormatMoney(decimal value) =>
        value.ToString("#,##0", CultureInfo.InvariantCulture);

    private static XmlWriter CreateXmlWriter(Stream output) =>
        XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });

    private static void WriteFrozenPane(XmlWriter xml, int xSplit, int ySplit, string topLeftCell)
    {
        xml.WriteStartElement("sheetViews");
        xml.WriteStartElement("sheetView");
        xml.WriteAttributeString("workbookViewId", "0");
        xml.WriteStartElement("pane");
        xml.WriteAttributeString("xSplit", xSplit.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("ySplit", ySplit.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("topLeftCell", topLeftCell);
        xml.WriteAttributeString("activePane", "bottomRight");
        xml.WriteAttributeString("state", "frozen");
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteColumns(XmlWriter xml, ReadOnlySpan<double> widths)
    {
        xml.WriteStartElement("cols");
        for (var i = 0; i < widths.Length; i++)
        {
            var colIndex = (i + 1).ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("col");
            xml.WriteAttributeString("min", colIndex);
            xml.WriteAttributeString("max", colIndex);
            xml.WriteAttributeString("width", widths[i].ToString("0.##", CultureInfo.InvariantCulture));
            xml.WriteAttributeString("customWidth", "1");
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    }

    private static void WriteAutoFilter(XmlWriter xml, string rangeRef)
    {
        xml.WriteStartElement("autoFilter");
        xml.WriteAttributeString("ref", rangeRef);
        xml.WriteEndElement();
    }

    private static void WriteRow(XmlWriter xml, int rowIndex, int height, ReadOnlySpan<CellSpec> cells)
    {
        var rowRef = rowIndex.ToString(CultureInfo.InvariantCulture);
        xml.WriteStartElement("row");
        xml.WriteAttributeString("r", rowRef);
        xml.WriteAttributeString("ht", height.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("customHeight", "1");

        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            xml.WriteStartElement("c");
            xml.WriteAttributeString("r", $"{ColumnName(i + 1)}{rowRef}");
            if (cell.Style != StyleDefault)
                xml.WriteAttributeString("s", cell.Style.ToString(CultureInfo.InvariantCulture));

            if (cell.Value is decimal or int or long)
            {
                xml.WriteElementString("v", Convert.ToString(cell.Value, CultureInfo.InvariantCulture));
            }
            else
            {
                // Inline strings cannot execute formulas, even if the first character is =, +, - or @.
                xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is");
                var text = Convert.ToString(cell.Value, CultureInfo.InvariantCulture) ?? "";
                xml.WriteElementString("t", new string(text.Where(XmlConvert.IsXmlChar).ToArray()));
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static string ColumnName(int oneBasedIndex)
    {
        Span<char> buffer = stackalloc char[4];
        var pos = buffer.Length;
        var current = oneBasedIndex;
        while (current > 0)
        {
            var modulo = (current - 1) % 26;
            buffer[--pos] = (char)('A' + modulo);
            current = (current - modulo) / 26;
        }
        return new string(buffer[pos..]);
    }

    private static string BuildStylesXml() =>
        """
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="1">
            <numFmt numFmtId="164" formatCode="#,##0"/>
          </numFmts>
          <fonts count="4">
            <font><sz val="10"/><color rgb="FF111827"/><name val="Calibri"/></font>
            <font><b/><sz val="14"/><color rgb="FF111827"/><name val="Calibri"/></font>
            <font><b/><sz val="10"/><color rgb="FF111827"/><name val="Calibri"/></font>
            <font><sz val="10"/><color rgb="FF4B5563"/><name val="Calibri"/></font>
          </fonts>
          <fills count="4">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE5E7EB"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF3F4F6"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="4">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border>
              <left style="thin"><color rgb="FFD1D5DB"/></left>
              <right style="thin"><color rgb="FFD1D5DB"/></right>
              <top style="thin"><color rgb="FFD1D5DB"/></top>
              <bottom style="thin"><color rgb="FFD1D5DB"/></bottom>
              <diagonal/>
            </border>
            <border>
              <left style="thin"><color rgb="FFD1D5DB"/></left>
              <right style="thin"><color rgb="FFD1D5DB"/></right>
              <top style="thin"><color rgb="FF374151"/></top>
              <bottom style="thin"><color rgb="FF374151"/></bottom>
              <diagonal/>
            </border>
            <border>
              <left style="thin"><color rgb="FFD1D5DB"/></left>
              <right style="thin"><color rgb="FFD1D5DB"/></right>
              <top style="thin"><color rgb="FF374151"/></top>
              <bottom style="double"><color rgb="FF374151"/></bottom>
              <diagonal/>
            </border>
          </borders>
          <cellStyleXfs count="1">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
          </cellStyleXfs>
          <cellXfs count="17">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="2" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="2" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="3" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
            <xf numFmtId="164" fontId="2" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="3" borderId="3" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="0" fontId="3" fillId="3" borderId="3" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="left" vertical="center"/></xf>
            <xf numFmtId="164" fontId="2" fillId="3" borderId="3" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
          </cellXfs>
          <cellStyles count="1">
            <cellStyle name="Normal" xfId="0" builtinId="0"/>
          </cellStyles>
        </styleSheet>
        """;

    private static void Add(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}

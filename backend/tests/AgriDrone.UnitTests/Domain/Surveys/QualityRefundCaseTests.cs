using System.Text.Json;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Domain.Surveys;

public sealed class QualityRefundCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void VerifiedReportApprovesFullAmountAndRecordsBankTransfer()
    {
        var (order, result) = PublishedCompletedOrder();
        var ownerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var refundCase = QualityRefundCase.Report(order, result, ownerId,
            [new ReportedPoleIssue("P-12", "FALSE_POSITIVE", "Cây thực tế khỏe")],
            "Kết quả báo cây bệnh sai", "photo-12", "Ngân hàng A", "1234567890", "NGUYEN VAN A",
            Now.AddHours(13));

        Assert.Equal(QualityRefundStatus.Submitted, refundCase.Status);
        Assert.Throws<InvalidOperationException>(() => refundCase.RecordTransfer(
            adminId, "TX-1", Now.AddHours(14), refundCase.Version, "minio://test/refund-evidence/receipt.png"));
        Assert.Throws<InvalidOperationException>(() => refundCase.Approve(
            adminId, "Chưa có xác minh", 1_600_000m, Now.AddHours(14)));

        refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", true, "Đối chiếu hiện trường xác nhận cây khỏe")],
            "Đã kiểm tra kết quả và trụ thực tế", Now.AddHours(13).AddMinutes(30), refundCase.Version);

        refundCase.Approve(adminId, "Đã đối chiếu ảnh và trụ thực tế", 1_600_000m, Now.AddHours(14));
        result.InvalidateForQualityRefund(refundCase.Id, adminId, Now.AddHours(14), result.Version);
        Assert.Equal(refundCase.Id, result.InvalidatedByQualityRefundCaseId);
        Assert.Throws<InvalidOperationException>(() => QualityRefundCase.Report(order, result, ownerId,
            [new ReportedPoleIssue("P-13", "FALSE_NEGATIVE", "Cây bệnh")],
            "Báo lại", null, "Ngân hàng A", "1234567890", "NGUYEN VAN A", Now.AddHours(15)));

        var approvedVersion = refundCase.Version;
        Assert.Throws<InvalidOperationException>(() => refundCase.RecordTransfer(
            adminId, "TX-1", Now.AddHours(15), approvedVersion - 1, "minio://test/refund-evidence/receipt.png"));
        Assert.Throws<ArgumentNullException>(() => refundCase.RecordTransfer(
            adminId, "TX-1", Now.AddHours(15), approvedVersion));
        Assert.Equal(QualityRefundStatus.Approved, refundCase.Status);
        refundCase.RecordTransfer(adminId, "TX-1", Now.AddHours(15), approvedVersion,
            "minio://test/refund-evidence/receipt.png");
        Assert.Throws<InvalidOperationException>(() => refundCase.RecordTransfer(
            adminId, "TX-2", Now.AddHours(16), refundCase.Version,
            "minio://test/refund-evidence/replacement.png"));
        Assert.Equal(QualityRefundStatus.Refunded, refundCase.Status);
        Assert.Equal("TX-1", refundCase.BankTransferReference);
        Assert.Equal(Now.AddHours(15), refundCase.TransferredAt);
        Assert.Equal(refundCase.TransferredAt, refundCase.RecordedAt);
        Assert.Equal("minio://test/refund-evidence/receipt.png", refundCase.TransferEvidenceReference);
    }

    [Fact]
    public void ReportRequiresDistinctPolesAndValidRecipient()
    {
        var (order, result) = PublishedCompletedOrder();
        Assert.Throws<ArgumentException>(() => QualityRefundCase.Report(order, result, Guid.NewGuid(),
            [new ReportedPoleIssue("P-12", "FALSE_POSITIVE", "Sai"), new ReportedPoleIssue("p-12", "WRONG_POLE", "Sai trụ")],
            "Báo sai", null, "Ngân hàng A", "1234567890", "NGUYEN VAN A", Now.AddHours(13)));
        Assert.Throws<ArgumentException>(() => QualityRefundCase.Report(order, result, Guid.NewGuid(),
            [new ReportedPoleIssue("P-12", "FALSE_POSITIVE", "Sai")],
            "Báo sai", null, "Ngân hàng A", "12AB", "NGUYEN VAN A", Now.AddHours(13)));
    }

    [Fact]
    public void RejectedReportKeepsPublishedResultCurrent()
    {
        var (order, result) = PublishedCompletedOrder();
        var refundCase = QualityRefundCase.Report(order, result, Guid.NewGuid(),
            [new ReportedPoleIssue("P-12", "WRONG_POLE", "Kết quả thuộc trụ khác")],
            "Báo sai trụ", null, "Ngân hàng A", "1234567890", "NGUYEN VAN A", Now.AddHours(13));

        refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", false, "Kết quả đúng trụ thực tế")],
            "Đã đối chiếu mã trụ", Now.AddHours(13).AddMinutes(30), refundCase.Version);
        Assert.Throws<InvalidOperationException>(() => refundCase.Approve(
            Guid.NewGuid(), "Duyệt sai", 1_600_000m, Now.AddHours(14)));
        refundCase.Reject(Guid.NewGuid(), "Đã đối chiếu, trụ trong kết quả đúng", Now.AddHours(14));

        Assert.Equal(QualityRefundStatus.Rejected, refundCase.Status);
        Assert.Null(result.InvalidatedAt);
        Assert.Throws<InvalidOperationException>(() => refundCase.Approve(
            Guid.NewGuid(), "Duyệt lại", 1_600_000m, Now.AddHours(15)));
    }

    [Fact]
    public void ManagerMustVerifyEveryReportedPoleExactlyOnce()
    {
        var (order, result) = PublishedCompletedOrder();
        var refundCase = QualityRefundCase.Report(order, result, Guid.NewGuid(),
            [new ReportedPoleIssue("P-12", "FALSE_POSITIVE", "Cây khỏe"),
             new ReportedPoleIssue("P-13", "WRONG_POLE", "Sai trụ")],
            "Báo sai", null, "Ngân hàng A", "1234567890", "NGUYEN VAN A", Now.AddHours(13));

        Assert.Throws<ArgumentException>(() => refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", true, "Đã kiểm tra")],
            "Thiếu một trụ", Now.AddHours(14), refundCase.Version));
        Assert.Throws<ArgumentException>(() => refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", true, "Đã kiểm tra"),
             new VerifiedPoleIssue("P-12", false, "Trùng trụ")],
            "Trùng trụ", Now.AddHours(14), refundCase.Version));
        Assert.Throws<InvalidOperationException>(() => refundCase.Reject(
            Guid.NewGuid(), "Chưa xác minh", Now.AddHours(14)));

        refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", true, "Xác nhận cây khỏe"),
             new VerifiedPoleIssue("P-13", false, "Mã trụ khớp")],
            "Đã kiểm tra đủ hai trụ", Now.AddHours(14), refundCase.Version);
        Assert.NotNull(refundCase.ManagerVerifiedAt);
        Assert.Throws<InvalidOperationException>(() => refundCase.VerifyByManager(Guid.NewGuid(),
            [new VerifiedPoleIssue("P-12", true, "Kiểm tra lại"),
             new VerifiedPoleIssue("P-13", false, "Kiểm tra lại")],
            "Không được xác minh lại", Now.AddHours(15), refundCase.Version));
    }

    [Fact]
    public void SplitCalculatorComboHealthOnlyLevel1RefundsOnlyHealthPartAndKeepsMapAndTravel()
    {
        // COMBO Binh Thuan: 400 poles * 17,000 = 6,800,000 (MAP 3.4M + Health 3.4M) + Travel 1.8M = 8,600,000
        // 40 / 400 Health poles confirmed wrong (10% -> Level 1), MAP 100% valid
        var issues = Enumerable.Range(1, 40)
            .Select(i => new ReportedPoleIssue($"P-{i:D3}", "FALSE_POSITIVE", "Cây khỏe"))
            .ToArray();
        var findings = issues
            .Select(x => new VerifiedPoleIssue(x.PoleCode, true, "Xác nhận sai"))
            .ToArray();

        var breakdown = QualityRefundSplitCalculator.Calculate(
            isCombo: true,
            mapTotalPoles: 400,
            healthTotalPoles: 400,
            pricePerPole: 17_000m,
            mappingPricePerPole: 8_500m,
            plantHealthPricePerPole: 8_500m,
            invoiceTotalAmount: 8_600_000m,
            travelFee: 1_800_000m,
            availableRefundCap: 8_600_000m,
            reportedIssues: issues,
            managerFindings: findings);

        Assert.Equal(QualityRefundSplitCalculator.TierNone, breakdown.MapPart.Tier);
        Assert.Equal(0m, breakdown.MapPart.SuggestedRefund);
        Assert.Equal(3_400_000m, breakdown.MapPart.ServiceFee);

        Assert.NotNull(breakdown.HealthPart);
        Assert.Equal(QualityRefundSplitCalculator.TierLevel1Partial, breakdown.HealthPart.Tier);
        Assert.Equal(10m, breakdown.HealthPart.ErrorRatioPercent);
        Assert.Equal(3_400_000m, breakdown.HealthPart.ServiceFee);
        Assert.Equal(340_000m, breakdown.HealthPart.SuggestedRefund);
        Assert.False(breakdown.HealthPart.RecommendReflight);

        Assert.False(breakdown.EntireOrderInvalidated);
        Assert.Equal(0m, breakdown.SuggestedTravelRefund);
        Assert.Equal(340_000m, breakdown.SuggestedTotalRefund);
    }

    [Fact]
    public void SplitCalculatorComboHealthLevel3WithValidMapRefunds100PercentHealthAndKeepsTravel()
    {
        // COMBO Binh Thuan: Health 240 / 400 confirmed wrong (60% -> Level 3), MAP valid -> refund 3.4M Health only, keep T (1.8M)
        var issues = Enumerable.Range(1, 240)
            .Select(i => new ReportedPoleIssue($"H-{i:D3}", "FALSE_NEGATIVE", "Bỏ sót bệnh"))
            .ToArray();
        var findings = issues
            .Select(x => new VerifiedPoleIssue(x.PoleCode, true, "Xác nhận sót bệnh"))
            .ToArray();

        var breakdown = QualityRefundSplitCalculator.Calculate(
            isCombo: true,
            mapTotalPoles: 400,
            healthTotalPoles: 400,
            pricePerPole: 17_000m,
            mappingPricePerPole: 8_500m,
            plantHealthPricePerPole: 8_500m,
            invoiceTotalAmount: 8_600_000m,
            travelFee: 1_800_000m,
            availableRefundCap: 8_600_000m,
            reportedIssues: issues,
            managerFindings: findings);

        Assert.NotNull(breakdown.HealthPart);
        Assert.Equal(QualityRefundSplitCalculator.TierLevel3FullPart, breakdown.HealthPart.Tier);
        Assert.True(breakdown.HealthPart.InvalidatesPart);
        Assert.Equal(3_400_000m, breakdown.HealthPart.SuggestedRefund);
        Assert.False(breakdown.EntireOrderInvalidated);
        Assert.Equal(0m, breakdown.SuggestedTravelRefund);
        Assert.Equal(3_400_000m, breakdown.SuggestedTotalRefund);
    }

    [Fact]
    public void SplitCalculatorComboBothPartsLevel3RefundsEntireOrderIncludingTravel()
    {
        // Small farm COMBO (100 poles -> hits floor 4,520,000 + Travel 250,000 = 4,770,000)
        // Both MAP (50 poles) and Health (50 poles) hit >= 50% -> splits floor 50/50 (2.26M each) and refunds Travel T (250k)
        var mapIssues = Enumerable.Range(1, 50)
            .Select(i => new ReportedPoleIssue($"M-{i:D3}", "WRONG_POLE", "Sai tọa độ trụ"));
        var healthIssues = Enumerable.Range(1, 50)
            .Select(i => new ReportedPoleIssue($"H-{i:D3}", "FALSE_POSITIVE", "Chẩn đoán sai"));
        var issues = mapIssues.Concat(healthIssues).ToArray();
        var findings = issues
            .Select(x => new VerifiedPoleIssue(x.PoleCode, true, "Xác nhận lỗi"))
            .ToArray();

        var breakdown = QualityRefundSplitCalculator.Calculate(
            isCombo: true,
            mapTotalPoles: 100,
            healthTotalPoles: 100,
            pricePerPole: 17_000m,
            mappingPricePerPole: 8_500m,
            plantHealthPricePerPole: 8_500m,
            invoiceTotalAmount: 4_770_000m,
            travelFee: 250_000m,
            availableRefundCap: 4_770_000m,
            reportedIssues: issues,
            managerFindings: findings);

        Assert.Equal(2_260_000m, breakdown.MapPart.ServiceFee);
        Assert.Equal(2_260_000m, breakdown.MapPart.SuggestedRefund);
        Assert.NotNull(breakdown.HealthPart);
        Assert.Equal(2_260_000m, breakdown.HealthPart.ServiceFee);
        Assert.Equal(2_260_000m, breakdown.HealthPart.SuggestedRefund);
        Assert.True(breakdown.EntireOrderInvalidated);
        Assert.Equal(250_000m, breakdown.SuggestedTravelRefund);
        Assert.Equal(4_770_000m, breakdown.SuggestedTotalRefund);
    }

    [Fact]
    public void SplitCalculatorMapOnlyLevel3RefundsServiceAndTravelWhileLevel2RecommendsReflightWithoutTravel()
    {
        // MAP 300 poles at Long An: 2,550,000 + Travel 250,000 = 2,800,000
        // Level 2: 90 / 300 = 30% -> 765,000 + Travel 0, RecommendReflight = true
        var level2Issues = Enumerable.Range(1, 90)
            .Select(i => new ReportedPoleIssue($"P-{i:D3}", "WRONG_POLE", "Sai trụ"))
            .ToArray();
        var level2Findings = level2Issues
            .Select(x => new VerifiedPoleIssue(x.PoleCode, true, "Xác nhận sai"))
            .ToArray();

        var level2 = QualityRefundSplitCalculator.Calculate(
            isCombo: false,
            mapTotalPoles: 300,
            healthTotalPoles: null,
            pricePerPole: 8_500m,
            mappingPricePerPole: null,
            plantHealthPricePerPole: null,
            invoiceTotalAmount: 2_800_000m,
            travelFee: 250_000m,
            availableRefundCap: 2_800_000m,
            reportedIssues: level2Issues,
            managerFindings: level2Findings);

        Assert.Null(level2.HealthPart);
        Assert.Equal(QualityRefundSplitCalculator.TierLevel2ReflightOrPartial, level2.MapPart.Tier);
        Assert.True(level2.MapPart.RecommendReflight);
        Assert.False(level2.EntireOrderInvalidated);
        Assert.Equal(765_000m, level2.MapPart.SuggestedRefund);
        Assert.Equal(0m, level2.SuggestedTravelRefund);
        Assert.Equal(765_000m, level2.SuggestedTotalRefund);

        // Level 3: 150 / 300 = 50% -> full MAP (2,550,000) + Travel (250,000) = 2,800,000
        var level3Issues = Enumerable.Range(1, 150)
            .Select(i => new ReportedPoleIssue($"P-{i:D3}", "WRONG_POLE", "Sai trụ"))
            .ToArray();
        var level3Findings = level3Issues
            .Select(x => new VerifiedPoleIssue(x.PoleCode, true, "Xác nhận sai"))
            .ToArray();

        var level3 = QualityRefundSplitCalculator.Calculate(
            isCombo: false,
            mapTotalPoles: 300,
            healthTotalPoles: null,
            pricePerPole: 8_500m,
            mappingPricePerPole: null,
            plantHealthPricePerPole: null,
            invoiceTotalAmount: 2_800_000m,
            travelFee: 250_000m,
            availableRefundCap: 2_800_000m,
            reportedIssues: level3Issues,
            managerFindings: level3Findings);

        Assert.Equal(QualityRefundSplitCalculator.TierLevel3FullPart, level3.MapPart.Tier);
        Assert.True(level3.EntireOrderInvalidated);
        Assert.Equal(2_550_000m, level3.MapPart.SuggestedRefund);
        Assert.Equal(250_000m, level3.SuggestedTravelRefund);
        Assert.Equal(2_800_000m, level3.SuggestedTotalRefund);
    }

    private static (SurveyOrder Order, SurveyResult Result) PublishedCompletedOrder()
    {
        var order = SurveyOrder.Create($"SO-{Guid.NewGuid():N}"[..20], Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), true, null, "test.v1",
            "NO_PREVIOUS_PUBLISHED_ORDER", Now);
        var managerId = Guid.NewGuid();
        order.MarkBaselineAppointmentConfirmed(Now.AddMinutes(1));
        order.RecordBaselineDepositConfirmed(Guid.NewGuid(), 5_000m, Now.AddMinutes(5));
        order.StartBaselineMapping(Now.AddHours(1));
        order.MarkBaselineCandidatesReady(Now.AddHours(2));
        order.SetFarmBoundaryFromOrthophoto(Guid.NewGuid(), managerId, Now.AddHours(3));
        order.RecordBaselinePublication(Guid.NewGuid(), ConfirmedSurveyPoleCount.Create(80), managerId, Now.AddHours(4));
        order.ConfirmPricing(Guid.NewGuid(), PricePerPole.Create(20_000m), CurrencyCode.Vnd, managerId, Now.AddHours(5));
        order.MarkPaidAppointmentConfirmed(Now.AddHours(6));
        order.MarkPaymentConfirmed(Now.AddHours(7));
        order.StartPaidService(Now.AddHours(8));
        order.MarkAnalysisReady(Now.AddHours(9));
        order.Complete(Now.AddHours(10));

        using var provenance = JsonDocument.Parse("{}");
        var result = SurveyResult.CreateForManagerReview(order.Id, order.TenantId,
            order.FarmId, SurveyServiceType.PlantHealth, provenance, Now.AddHours(11));
        result.Approve(managerId, Now.AddHours(12));
        result.Publish(managerId, Now.AddHours(12).AddMinutes(1));
        return (order, result);
    }
}

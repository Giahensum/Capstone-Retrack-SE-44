namespace Retrack.API.Services.Factory;

/// <summary>
/// Phẩm cấp KCS tự động theo độ tinh khiết và tạp chất. Server là nguồn quyết định: phẩm cấp client gửi lên bị bỏ qua.
/// Hạng chỉ là nhãn chất lượng, không quyết định chấp nhận lô (xem MinimumPurityPercent) và không tự tính giá.
/// Độ ẩm được lưu để tham khảo, chưa tham gia xếp hạng vì bảng tiêu chí chưa có ngưỡng số.
/// </summary>
public static class QualityGradeRules
{
    public const decimal GradeAMinPurity = 95, GradeAMaxContamination = 2;
    public const decimal GradeCMaxPurityExclusive = 70, GradeCMinContaminationExclusive = 10;

    public static string Compute(decimal purityPercent, decimal contaminationPercent)
    {
        if (purityPercent < GradeCMaxPurityExclusive || contaminationPercent > GradeCMinContaminationExclusive) return "C";
        return purityPercent >= GradeAMinPurity && contaminationPercent <= GradeAMaxContamination ? "A" : "B";
    }
}

namespace Retrack.API.Services.Liquidation;

public static class LiquidationRules
{
    public static void CheckMoney(decimal amount)
    {
        if (amount <= 0 || amount > 1_000_000_000_000 || decimal.Truncate(amount) != amount)
            throw new ArgumentException("Giá phải là số nguyên VND dương, tối đa 1.000 tỷ.");
    }
    public static void CheckSchedule(DateTime surveyStart, DateTime surveyEnd, DateTime start, DateTime end, DateTime collectionDeadline)
    {
        if (new[] { surveyStart, surveyEnd, start, end, collectionDeadline }.Any(x => x.Kind != DateTimeKind.Utc) ||
            end > DateTime.MaxValue.AddMinutes(-10) || surveyStart >= surveyEnd || surveyEnd > start || start >= end || end.AddMinutes(10) > collectionDeadline)
            throw new ArgumentException("Cần lịch UTC hợp lệ: khảo sát kết thúc trước trả giá; hạn thu gom phải sau giờ đóng ít nhất 10 phút (thời gian gia hạn tối đa).");
    }
    public static DateTime Extend(DateTime now, DateTime end, DateTime hardEnd) =>
        end - now < TimeSpan.FromMinutes(2) ? (now.AddMinutes(2) < hardEnd ? now.AddMinutes(2) : hardEnd) : end;
    public static string Phase(string status, DateTime now, DateTime surveyStart, DateTime surveyEnd, DateTime start, DateTime end) =>
        status != "PUBLISHED" ? status : now >= end ? "CLOSING" : now >= start ? "BIDDING" :
        now >= surveyStart && now < surveyEnd ? "SURVEY" : "UPCOMING";

    /// <summary>
    /// Bước chờ kế tiếp có thể bỏ qua (chỉ dùng cho demo/kiểm thử, khi máy chủ bật Liquidation:AllowTimeSkip):
    /// START_SURVEY → END_SURVEY → START_BIDDING → END_BIDDING. Trả null khi phiên không còn mở hoặc đã tới giờ đóng (worker sẽ chốt).
    /// </summary>
    public static string? NextSkipStep(string status, DateTime now, DateTime surveyStart, DateTime surveyEnd, DateTime start, DateTime end) =>
        status != "PUBLISHED" ? null :
        now < surveyStart ? "START_SURVEY" :
        now < surveyEnd ? "END_SURVEY" :
        now < start ? "START_BIDDING" :
        now < end ? "END_BIDDING" : null;

    /// <summary>
    /// Dời đúng một mốc về hiện tại nhưng vẫn thỏa ràng buộc ck_liquidation_lots_schedule của DB:
    /// survey_start &lt; survey_end &lt;= bidding_start &lt; original_end &lt;= bidding_end. Giờ đóng mới áp cho cả original_end và bidding_end.
    /// Mỗi mốc cách mốc trước ít nhất 1 giây để bất đẳng thức chặt luôn đúng dù bấm liên tiếp.
    /// </summary>
    public static (DateTime SurveyStart, DateTime SurveyEnd, DateTime BiddingStart, DateTime Closing) SkipSchedule(
        string step, DateTime now, DateTime surveyStart, DateTime surveyEnd, DateTime start, DateTime end)
    {
        var tick = TimeSpan.FromSeconds(1);
        return step switch
        {
            "START_SURVEY" => (now, surveyEnd, start, end),
            "END_SURVEY" => (surveyStart, MinOf(MaxOf(now, surveyStart + tick), start), start, end),
            "START_BIDDING" => (surveyStart, surveyEnd, now, end),
            "END_BIDDING" => (surveyStart, surveyEnd, start, MinOf(MaxOf(now, start + tick), end)),
            _ => throw new ArgumentException("Bước bỏ qua thời gian chờ không hợp lệ.")
        };
    }

    private static DateTime MaxOf(DateTime a, DateTime b) => a >= b ? a : b;
    private static DateTime MinOf(DateTime a, DateTime b) => a <= b ? a : b;
}

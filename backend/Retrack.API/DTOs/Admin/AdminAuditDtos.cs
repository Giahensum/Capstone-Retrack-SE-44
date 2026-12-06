namespace Retrack.API.DTOs.Admin;

/// <summary>Bộ lọc nhật ký lấy từ query string. From/To là ngày theo giờ Việt Nam, tính cả hai đầu.</summary>
public class AuditLogFilterDto
{
    public Guid? UserId { get; set; }
    public string? Action { get; set; }
    public string? EntityName { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? Search { get; set; }
}

public class AuditLogPageDto : PagedResult<AuditLogDto>
{
    /// <summary>True khi tìm kiếm khớp quá nhiều dòng nên chỉ đối chiếu phần mới nhất; cần thu hẹp bộ lọc.</summary>
    public bool SearchTruncated { get; set; }
}

public record AuditEntityOptionDto(string Name, List<string> Actions);

public record AuditActorDto(Guid Id, string Name, string Role);

public record AuditLogOptionsDto(List<AuditEntityOptionDto> Entities, List<string> Actions, List<AuditActorDto> Actors);

public record AuditExportFileDto(byte[] Content, string FileName, int RowCount, bool Truncated);

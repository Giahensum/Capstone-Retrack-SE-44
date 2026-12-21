using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Retrack.API.Models
{
    /// <summary>
    /// Refresh token của phiên web. Chỉ lưu mã băm SHA-256; giá trị thật nằm trong cookie HttpOnly của trình duyệt.
    /// Mỗi lần làm mới sẽ xoay vòng token mới cùng một FamilyId để phát hiện dùng lại token cũ.
    /// </summary>
    [Table("refresh_tokens")]
    public class RefreshToken
    {
        [Key, Column("id")]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Column("user_id")]
        public Guid UserId { get; set; }

        [Required, MaxLength(64), Column("token_hash")]
        public string TokenHash { get; set; } = string.Empty;

        [Column("family_id")]
        public Guid FamilyId { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("expires_at")]
        public DateTime ExpiresAt { get; set; }

        [Column("revoked_at")]
        public DateTime? RevokedAt { get; set; }
    }
}

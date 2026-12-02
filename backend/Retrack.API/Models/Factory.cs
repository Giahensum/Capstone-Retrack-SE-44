using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Retrack.API.Models
{
    [Table("factories")]
    public class Factory
    {
        [Key]
        [Column("id")]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [Column("owner_id")]
        public Guid OwnerId { get; set; }

        [Required]
        [Column("name")]
        [MaxLength(255)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [Column("address")]
        public string Address { get; set; } = string.Empty;
        [Column("province_code")] public int? ProvinceCode { get; set; }

        [Column("latitude")]
        public decimal? Latitude { get; set; }

        [Column("longitude")]
        public decimal? Longitude { get; set; }

        [Column("rating")]
        public decimal Rating { get; set; } = 0.0m;

        [Column("tax_code"), MaxLength(50)] public string? TaxCode { get; set; }
        [Column("industrial_zone"), MaxLength(200)] public string? IndustrialZone { get; set; }
        [Column("contact_phone"), MaxLength(30)] public string? ContactPhone { get; set; }
        [Column("business_license_url")] public string? BusinessLicenseUrl { get; set; }
        [Column("environmental_license_url")] public string? EnvironmentalLicenseUrl { get; set; }
        [Column("verification_status"), MaxLength(30)] public string? VerificationStatus { get; set; } = "UNVERIFIED";
        [Column("verification_submitted_at")] public DateTime? VerificationSubmittedAt { get; set; }
        [Column("verification_reviewed_at")] public DateTime? VerificationReviewedAt { get; set; }
        [Column("verification_reviewed_by")] public Guid? VerificationReviewedBy { get; set; }
        [Column("verification_reason"), MaxLength(1000)] public string? VerificationReason { get; set; }
        [Column("capacity_kg_per_month")] public decimal CapacityKgPerMonth { get; set; }
        [Column("minimum_purity_percent")] public decimal MinimumPurityPercent { get; set; }
        [Column("accepted_materials")] public string AcceptedMaterialsCsv { get; set; } = "PET";

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Navigation
        [ForeignKey("OwnerId")]
        public User? Owner { get; set; }
        public ICollection<FactoryDemand> Demands { get; set; } = new List<FactoryDemand>();
        public ICollection<FactoryDepotPartnership> Partnerships { get; set; } = new List<FactoryDepotPartnership>();
        public ICollection<BatchQualityCheck> QualityChecks { get; set; } = new List<BatchQualityCheck>();
    }
}


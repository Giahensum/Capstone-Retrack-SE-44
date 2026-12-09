// Phẩm cấp KCS tự động; phải khớp QualityGradeRules.cs ở backend (server mới là nguồn quyết định, đây chỉ để xem trước).
export function qualityGrade(purity, contamination) {
  const p = Number(purity);
  const c = Number(contamination);
  if (p < 70 || c > 10) return "C";
  return p >= 95 && c <= 2 ? "A" : "B";
}

-- Chỉ chạy khối này trên DB cũ sau khi đã sao lưu. Không chạy kèm seed demo.
-- Giữ quyền của Factory hiện có; tài khoản mới phải nộp hồ sơ để Admin duyệt.
BEGIN;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_status VARCHAR(30);
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_submitted_at TIMESTAMPTZ;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reviewed_at TIMESTAMPTZ;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reviewed_by UUID REFERENCES users(id);
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reason VARCHAR(1000);
UPDATE factories SET verification_status = 'APPROVED' WHERE verification_status IS NULL;
ALTER TABLE factories ALTER COLUMN verification_status SET DEFAULT 'UNVERIFIED';
ALTER TABLE factories ALTER COLUMN verification_status SET NOT NULL;
CREATE INDEX IF NOT EXISTS ix_factories_verification_queue ON factories (verification_status, verification_submitted_at DESC, id);
COMMIT;

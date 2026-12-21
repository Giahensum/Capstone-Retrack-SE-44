-- =====================================================
-- RETRACK — KHỞI TẠO TOÀN HỆ THỐNG VÀ DỮ LIỆU DEMO
-- Máy mới: tạo database rỗng bằng pgAdmin, mở Query Tool của đúng DB,
-- mở file này và nhấn F5 để chạy TOÀN BỘ, không cần lệnh terminal.
-- Đây là FILE KHỞI TẠO DUY NHẤT của dự án: schema + seed chung + demo Employee/Driver/điều phối.
-- Mặc định có seed demo các role tại Đà Nẵng. Không dùng cho production.
-- Muốn chỉ tạo cấu trúc: đổi retrack.seed_demo từ 'on' thành 'off' bên dưới.
-- Không thay kết nối/mật khẩu PostgreSQL; cấu hình backend bằng .env local.
-- File khởi tạo không thay thế quy trình nâng cấp database có dữ liệu thật.
-- Nếu lỗi: toàn bộ transaction chưa được ghi; chạy ROLLBACK; trước khi thử lại.
-- =====================================================

BEGIN;
SET LOCAL retrack.seed_demo = 'on';

-- RETRACK_SCHEMA_BEGIN
-- UUID dùng hàm lõi của PostgreSQL, không phụ thuộc extension hoặc schema cài đặt.

-- ===================================
-- MODULE 1: HỆ THỐNG & TÀI KHOẢN (ROLES)
-- ===================================

-- Bảng cấu hình hệ thống (Admin quản lý phí)
CREATE TABLE IF NOT EXISTS system_configs (
    config_key      VARCHAR(50)  PRIMARY KEY,
    config_value    TEXT         NOT NULL,
    description     TEXT,
    updated_at      TIMESTAMPTZ  DEFAULT NOW()
);
ALTER TABLE system_configs ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ;
ALTER TABLE system_configs ALTER COLUMN updated_at SET DEFAULT NOW();
UPDATE system_configs SET updated_at = NOW() WHERE updated_at IS NULL;

-- Insert mặc định
INSERT INTO system_configs (config_key, config_value, description)
VALUES ('PLATFORM_FEE_PERCENTAGE', '5.00', 'Phí nền tảng mặc định 5%')
ON CONFLICT (config_key) DO NOTHING;
-- Không ghi đè mức phí Admin đã cấu hình khi chạy lại/nâng cấp.

-- Bảng người dùng
CREATE TABLE IF NOT EXISTS users (
    id              UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    email           VARCHAR(255) UNIQUE NOT NULL,
    password_hash   TEXT         NOT NULL,
    role            VARCHAR(50)  NOT NULL,   -- SELLER, DEPOT_OWNER, DEPOT_EMPLOYEE, DRIVER, FACTORY, ADMIN
    full_name       VARCHAR(255) NOT NULL,
    phone           VARCHAR(20)  NOT NULL,
    bank_name       VARCHAR(255),
    bank_account_number VARCHAR(100),
    bank_account_name VARCHAR(255),
    bank_qr_url     VARCHAR(2048),
    avatar_url      VARCHAR(2048),
    is_active       BOOLEAN      DEFAULT TRUE,
    created_at      TIMESTAMPTZ  DEFAULT NOW(),
    updated_at      TIMESTAMPTZ  DEFAULT NOW()
);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_name VARCHAR(255);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_account_number VARCHAR(100);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_account_name VARCHAR(255);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_qr_url VARCHAR(2048);

-- Bảng kho/depot
CREATE TABLE IF NOT EXISTS depots (
    id              UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    owner_id        UUID         NOT NULL REFERENCES users(id),
    name            VARCHAR(255) NOT NULL,
    address         TEXT         NOT NULL,
    latitude        DECIMAL(10, 7),
    longitude       DECIMAL(10, 7),
    rating          DECIMAL(3, 2) DEFAULT 0.0,
    contact_phone   VARCHAR(20),
    tax_code        TEXT,
    description     TEXT,
    created_at      TIMESTAMPTZ  DEFAULT NOW()
);
ALTER TABLE depots ADD COLUMN IF NOT EXISTS contact_phone VARCHAR(20);
ALTER TABLE depots ADD COLUMN IF NOT EXISTS tax_code TEXT;
ALTER TABLE depots ADD COLUMN IF NOT EXISTS description TEXT;

-- Bảng nhà máy
CREATE TABLE IF NOT EXISTS factories (
    id              UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    owner_id        UUID         NOT NULL REFERENCES users(id),
    name            VARCHAR(255) NOT NULL,
    address         TEXT         NOT NULL,
    latitude        DECIMAL(10, 7),
    longitude       DECIMAL(10, 7),
    rating          DECIMAL(3, 2) DEFAULT 0.0,
    tax_code        VARCHAR(50),
    industrial_zone VARCHAR(200),
    contact_phone   VARCHAR(30),
    business_license_url TEXT,
    environmental_license_url TEXT,
    verification_status VARCHAR(30) NOT NULL DEFAULT 'UNVERIFIED',
    verification_submitted_at TIMESTAMPTZ,
    verification_reviewed_at TIMESTAMPTZ,
    verification_reviewed_by UUID REFERENCES users(id),
    verification_reason VARCHAR(1000),
    capacity_kg_per_month DECIMAL(18, 2) NOT NULL DEFAULT 0,
    minimum_purity_percent DECIMAL(5, 2) NOT NULL DEFAULT 0,
    accepted_materials TEXT NOT NULL DEFAULT 'PET',
    created_at      TIMESTAMPTZ  DEFAULT NOW()
);

-- Tỉnh nhà máy là dữ liệu có cấu trúc; không đoán tỉnh từ địa chỉ/tọa độ của hồ sơ thật.
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_status VARCHAR(30);
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_submitted_at TIMESTAMPTZ;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reviewed_at TIMESTAMPTZ;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reviewed_by UUID REFERENCES users(id);
ALTER TABLE factories ADD COLUMN IF NOT EXISTS verification_reason VARCHAR(1000);
UPDATE factories SET verification_status = 'APPROVED' WHERE verification_status IS NULL;
ALTER TABLE factories ALTER COLUMN verification_status SET DEFAULT 'UNVERIFIED';
ALTER TABLE factories ALTER COLUMN verification_status SET NOT NULL;
ALTER TABLE factories ADD COLUMN IF NOT EXISTS province_code INTEGER
    CHECK (province_code IS NULL OR province_code BETWEEN 1 AND 99);
CREATE INDEX IF NOT EXISTS ix_factories_province_code ON factories(province_code)
    WHERE province_code IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_factories_verification_queue ON factories (verification_status, verification_submitted_at DESC, id);

-- Nhân viên & Tài xế thuộc về 1 Depot
CREATE TABLE IF NOT EXISTS depot_staffs (
    id              UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    depot_id        UUID         NOT NULL REFERENCES depots(id),
    user_id         UUID         NOT NULL REFERENCES users(id),
    staff_type      VARCHAR(50)  NOT NULL,   -- DEPOT_EMPLOYEE, DRIVER
    is_active       BOOLEAN      DEFAULT TRUE
);

-- ===================================
-- MODULE 2: GIAI ĐOẠN 1 - THU GOM PHẾ LIỆU & PHÍ MẶC ĐỊNH 5%
-- ===================================

-- Yêu cầu thu gom của Seller
CREATE TABLE IF NOT EXISTS pickup_requests (
    id                       UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    seller_id                UUID         NOT NULL REFERENCES users(id),
    target_depot_id          UUID         REFERENCES depots(id),
    accepted_collector_id    UUID         REFERENCES users(id),
    description              TEXT,
    request_image_url        TEXT,
    address                  TEXT         NOT NULL,
    latitude                 DECIMAL(10, 7),
    longitude                DECIMAL(10, 7),
    preferred_datetime       TIMESTAMPTZ,
    checkin_image_url        TEXT,
    -- Hạch toán tài chính (mức phí mặc định 5%, lưu riêng theo từng giao dịch)
    gross_amount             DECIMAL(18, 2) DEFAULT 0,
    platform_fee_percentage  DECIMAL(5, 2)  DEFAULT 0,
    platform_fee_amount      DECIMAL(18, 2) DEFAULT 0,
    net_amount               DECIMAL(18, 2) DEFAULT 0,
    payment_proof_url        TEXT,
    status                   VARCHAR(50)  NOT NULL DEFAULT 'PENDING',
    -- PENDING, SCHEDULED, WEIGHED, SELLER_CONFIRMED, AWAITING_PAYMENT, PAYMENT_SENT, DONE
    created_at               TIMESTAMPTZ  DEFAULT NOW(),
    updated_at               TIMESTAMPTZ  DEFAULT NOW()
);

-- Bằng chứng UC-51 và phiên bản bản nháp UC-52/53.
CREATE TABLE IF NOT EXISTS pickup_checkins (
    pickup_request_id UUID PRIMARY KEY REFERENCES pickup_requests(id) ON DELETE CASCADE,
    employee_id UUID NOT NULL REFERENCES users(id),
    latitude DOUBLE PRECISION NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude DOUBLE PRECISION NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    accuracy_meters DOUBLE PRECISION NOT NULL CHECK (accuracy_meters BETWEEN 0 AND 50),
    distance_meters DOUBLE PRECISION NOT NULL CHECK (distance_meters BETWEEN 0 AND 200),
    location_recorded_at TIMESTAMPTZ NOT NULL,
    photo_taken_at TIMESTAMPTZ NOT NULL,
    checked_in_at TIMESTAMPTZ NOT NULL,
    image_url TEXT NOT NULL,
    revision INTEGER NOT NULL DEFAULT 0 CHECK (revision >= 0)
);

-- Chi tiết các loại phế liệu (NV cân và nhập)
CREATE TABLE IF NOT EXISTS pickup_request_items (
    id                  UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    pickup_request_id   UUID         NOT NULL REFERENCES pickup_requests(id) ON DELETE CASCADE,
    material_type       VARCHAR(100) NOT NULL,
    weight_kg           DECIMAL(10, 2) NOT NULL,
    price_per_kg        DECIMAL(18, 2) NOT NULL,
    sub_total           DECIMAL(18, 2) NOT NULL
);

-- Đánh giá Seller dành cho Depot
CREATE TABLE IF NOT EXISTS seller_depot_reviews (
    id                  UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    pickup_request_id   UUID         NOT NULL REFERENCES pickup_requests(id),
    depot_id            UUID         NOT NULL REFERENCES depots(id),
    rating              INT          CHECK (rating >= 1 AND rating <= 5),
    comment             TEXT,
    created_at          TIMESTAMPTZ  DEFAULT NOW()
);

-- ===================================
-- MODULE 3: DEMAND BOARD & LÔ HÀNG (GIAI ĐOẠN 2)
-- ===================================

-- Bảng nhu cầu nhà máy (Demand Board)
CREATE TABLE IF NOT EXISTS factory_demands (
    id                  UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    factory_id          UUID         NOT NULL REFERENCES factories(id),
    material_type       VARCHAR(100) NOT NULL,
    required_weight_kg  DECIMAL(18, 2) NOT NULL,
    min_price_per_kg    DECIMAL(18, 2),
    max_price_per_kg    DECIMAL(18, 2),
    deadline            TIMESTAMPTZ  NOT NULL,
    is_active           BOOLEAN      DEFAULT TRUE,
    note                TEXT,
    created_at          TIMESTAMPTZ  DEFAULT NOW(),
    updated_at          TIMESTAMPTZ  DEFAULT NOW()
);

-- Quan hệ đối tác Depot - Factory
CREATE TABLE IF NOT EXISTS factory_depot_partnerships (
    id          UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    depot_id    UUID        NOT NULL REFERENCES depots(id),
    factory_id  UUID        NOT NULL REFERENCES factories(id),
    status      VARCHAR(50) NOT NULL DEFAULT 'PENDING',   -- PENDING, APPROVED, BLOCKED
    created_at  TIMESTAMPTZ DEFAULT NOW(),
    updated_at  TIMESTAMPTZ DEFAULT NOW(),
    blocked_by_depot BOOLEAN NOT NULL DEFAULT FALSE,
    blocked_by_factory BOOLEAN NOT NULL DEFAULT FALSE,
    contract_code VARCHAR(50),
    contract_version INT NOT NULL DEFAULT 0,
    contract_terms TEXT,
    contract_terms_hash VARCHAR(64),
    contract_status VARCHAR(30),
    factory_signed_by UUID REFERENCES users(id),
    factory_signed_at TIMESTAMPTZ,
    depot_signed_by UUID REFERENCES users(id),
    depot_signed_at TIMESTAMPTZ,
    contract_effective_at TIMESTAMPTZ,
    contract_expires_at TIMESTAMPTZ,
    termination_status VARCHAR(30),
    termination_requested_by UUID REFERENCES users(id),
    termination_requested_at TIMESTAMPTZ,
    termination_reason VARCHAR(2000),
    terminated_at TIMESTAMPTZ,
    CONSTRAINT uq_factory_depot UNIQUE (depot_id, factory_id)
);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS blocked_by_depot BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS blocked_by_factory BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_code VARCHAR(50);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_version INT NOT NULL DEFAULT 0;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_terms TEXT;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_terms_hash VARCHAR(64);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_status VARCHAR(30);
-- Ký điện tử hợp đồng bằng DocuSign (sandbox)
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS esign_envelope_id VARCHAR(64);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS esign_status VARCHAR(30);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS esign_terms_hash VARCHAR(64);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS esign_sent_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS esign_completed_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS factory_signed_by UUID REFERENCES users(id);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS factory_signed_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS depot_signed_by UUID REFERENCES users(id);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS depot_signed_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_effective_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS contract_expires_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS termination_status VARCHAR(30);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS termination_requested_by UUID REFERENCES users(id);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS termination_requested_at TIMESTAMPTZ;
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS termination_reason VARCHAR(2000);
ALTER TABLE factory_depot_partnerships ADD COLUMN IF NOT EXISTS terminated_at TIMESTAMPTZ;

-- Lô hàng tồn kho
CREATE TABLE IF NOT EXISTS inventory_batches (
    id                  UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    depot_id            UUID         NOT NULL REFERENCES depots(id),
    target_factory_id   UUID         REFERENCES factories(id),
    direct_offer_factory_id UUID     REFERENCES factories(id),
    material_type       VARCHAR(100) NOT NULL,
    declared_weight_kg  DECIMAL(18, 2) NOT NULL,
    description         TEXT,
    status              VARCHAR(50)  NOT NULL,
    actual_weight_kg    DECIMAL(18, 2),
    factory_received_at TIMESTAMPTZ,
    factory_decided_at  TIMESTAMPTZ,
    rejection_reason    TEXT,
    agreed_price_per_kg DECIMAL(18, 2),
    gross_amount        DECIMAL(18, 2),
    vat_treatment       VARCHAR(30),
    vat_percentage      DECIMAL(5, 2),
    vat_amount          DECIMAL(18, 2),
    invoice_total_amount DECIMAL(18, 2),
    price_includes_vat  BOOLEAN NOT NULL DEFAULT FALSE,
    platform_fee_amount DECIMAL(18, 2),
    net_amount          DECIMAL(18, 2),
    payment_reference   VARCHAR(200),
    settled_at          TIMESTAMPTZ,
    depot_payment_confirmed_at TIMESTAMPTZ,
    depot_payment_confirmed_by UUID REFERENCES users(id),
    code                VARCHAR(40),
    image_urls          TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[],
    -- MARKETPLACE, PENDING_APPROVAL, TRANSPORT_READY, COMPLETED
    created_at          TIMESTAMPTZ  DEFAULT NOW(),
    updated_at          TIMESTAMPTZ  DEFAULT NOW()
);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS code VARCHAR(40);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS image_urls TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[];
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS vat_treatment VARCHAR(30);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS vat_percentage DECIMAL(5, 2);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS vat_amount DECIMAL(18, 2);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS invoice_total_amount DECIMAL(18, 2);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS price_includes_vat BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS depot_payment_confirmed_at TIMESTAMPTZ;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS depot_payment_confirmed_by UUID REFERENCES users(id);
CREATE SEQUENCE IF NOT EXISTS depot_batch_number START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
CREATE UNIQUE INDEX IF NOT EXISTS ix_inventory_batches_code ON inventory_batches(code);

-- ===================================
-- MODULE 4: VẬN CHUYỂN & QC & QUYẾT TOÁN CÓ PHÍ (GIAI ĐOẠN 3)
-- ===================================

-- Công việc vận chuyển
CREATE TABLE IF NOT EXISTS transport_jobs (
    id                          UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    batch_id                    UUID        NOT NULL UNIQUE REFERENCES inventory_batches(id),
    driver_id                   UUID        REFERENCES users(id),
    status                      VARCHAR(50) NOT NULL DEFAULT 'PENDING',  -- PENDING, IN_TRANSIT, DELIVERED
    checkin_depot_image_url     TEXT,
    checkout_factory_image_url  TEXT,
    created_at                  TIMESTAMPTZ DEFAULT NOW(),
    updated_at                  TIMESTAMPTZ DEFAULT NOW()
);

-- Bảng giá tham khảo. Giá trong ứng dụng phải được Admin cập nhật kèm nguồn.
CREATE TABLE IF NOT EXISTS market_prices (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    material_type   VARCHAR(100) NOT NULL,
    price_per_kg    DECIMAL(18, 2) NOT NULL CHECK (price_per_kg > 0),
    effective_date  TIMESTAMPTZ NOT NULL,
    source          TEXT,
    created_at      TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Kiểm tra chất lượng tại nhà máy
CREATE TABLE IF NOT EXISTS batch_quality_checks (
    id                      UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    batch_id                UUID         NOT NULL UNIQUE REFERENCES inventory_batches(id),
    factory_id              UUID         NOT NULL REFERENCES factories(id),
    actual_weight_kg        DECIMAL(18, 2) NOT NULL,
    grade                   VARCHAR(10)  NOT NULL,
    agreed_price_per_kg     DECIMAL(18, 2) NOT NULL,
    -- Hạch toán tài chính (mức phí mặc định 5%, lưu riêng theo từng giao dịch)
    gross_amount            DECIMAL(18, 2) NOT NULL,
    vat_treatment           VARCHAR(30) NOT NULL DEFAULT 'NOT_APPLICABLE',
    vat_percentage          DECIMAL(5, 2) NOT NULL DEFAULT 0,
    vat_amount              DECIMAL(18, 2) NOT NULL DEFAULT 0,
    invoice_total_amount    DECIMAL(18, 2) NOT NULL DEFAULT 0,
    price_includes_vat      BOOLEAN NOT NULL DEFAULT FALSE,
    invoice_date            DATE,
    seller_tax_code         VARCHAR(50),
    vat_legal_basis         VARCHAR(500),
    platform_fee_percentage DECIMAL(5, 2)  DEFAULT 0,
    platform_fee_amount     DECIMAL(18, 2) DEFAULT 0,
    net_amount              DECIMAL(18, 2) NOT NULL,
    payment_proof_url       TEXT,
    is_accepted             BOOLEAN      NOT NULL,
    gross_weight_kg         DECIMAL(18, 2),
    tare_weight_kg          DECIMAL(18, 2),
    difference_percentage  DECIMAL(8, 2),
    ticket_number           VARCHAR(100),
    ticket_image_url        TEXT,
    purity_percent          DECIMAL(5, 2),
    moisture_percent        DECIMAL(5, 2),
    contamination_percent   DECIMAL(5, 2),
    quality_note            TEXT,
    resolution              VARCHAR(20),
    invoice_number          VARCHAR(100),
    invoice_file_url        TEXT,
    invoice_status          VARCHAR(30),
    created_at              TIMESTAMPTZ  DEFAULT NOW()
);
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS vat_treatment VARCHAR(30) NOT NULL DEFAULT 'NOT_APPLICABLE';
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS vat_percentage DECIMAL(5, 2) NOT NULL DEFAULT 0;
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS vat_amount DECIMAL(18, 2) NOT NULL DEFAULT 0;
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS invoice_total_amount DECIMAL(18, 2) NOT NULL DEFAULT 0;
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS price_includes_vat BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS invoice_date DATE;
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS seller_tax_code VARCHAR(50);
ALTER TABLE batch_quality_checks ADD COLUMN IF NOT EXISTS vat_legal_basis VARCHAR(500);

-- Factory đánh giá Depot
CREATE TABLE IF NOT EXISTS factory_depot_reviews (
    id          UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    batch_id    UUID        NOT NULL REFERENCES inventory_batches(id),
    factory_id  UUID        NOT NULL REFERENCES factories(id),
    depot_id    UUID        NOT NULL REFERENCES depots(id),
    rating      INT         CHECK (rating >= 1 AND rating <= 5),
    comment     TEXT,
    created_at  TIMESTAMPTZ DEFAULT NOW()
);

-- ===================================
-- MODULE 5: REVENUE - DOANH THU NỀN TẢNG
-- ===================================

-- Bảng lưu vết doanh thu của nền tảng để hiển thị cho Admin
CREATE TABLE IF NOT EXISTS platform_transactions (
    id          UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    source_type VARCHAR(50) NOT NULL,  -- 'PICKUP_REQUEST' hoặc 'BATCH_ORDER'
    source_id   UUID        NOT NULL,  -- ID của pickup_requests hoặc inventory_batches
    fee_amount  DECIMAL(18, 2) NOT NULL,
    payer_id    UUID,                  -- Người trả phí, nếu giao dịch cũ có thông tin này
    transaction_amount DECIMAL(18, 2), -- Giá trị giao dịch gốc, nếu có
    fee_percentage DECIMAL(5, 2),      -- Tỷ lệ phí đã áp dụng, nếu có
    description TEXT,
    created_at  TIMESTAMPTZ DEFAULT NOW()
);
ALTER TABLE platform_transactions ADD COLUMN IF NOT EXISTS payer_id UUID;
ALTER TABLE platform_transactions ADD COLUMN IF NOT EXISTS transaction_amount DECIMAL(18, 2);
ALTER TABLE platform_transactions ADD COLUMN IF NOT EXISTS fee_percentage DECIMAL(5, 2);

-- ===================================
-- MODULE 6: ADMIN - AUDIT LOG, HÓA ĐƠN PHÍ, THÔNG BÁO
-- ===================================

-- Nhật ký hành động của Admin trên hệ thống (tạo/sửa/xóa user, giá tham khảo, cấu hình phí, hóa đơn...)
CREATE TABLE IF NOT EXISTS audit_logs (
    id          UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id     UUID         REFERENCES users(id) ON DELETE SET NULL,  -- NULL nếu user bị xóa, log vẫn giữ lại
    action      VARCHAR(100) NOT NULL,   -- CREATE, UPDATE, DELETE, ACTIVATE, DEACTIVATE, MARK_PAID, GENERATE...
    entity_name VARCHAR(100) NOT NULL,   -- User, MarketPrice, SystemConfig, PlatformInvoice...
    entity_id   UUID,
    old_data    TEXT,   -- JSON snapshot trước khi đổi
    new_data    TEXT,   -- JSON snapshot sau khi đổi
    created_at  TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

-- Thông báo trong hệ thống (ví dụ: nhắc thanh toán hóa đơn phí nền tảng)
CREATE TABLE IF NOT EXISTS notifications (
    id          UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id     UUID         NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    title       VARCHAR(255) NOT NULL,
    message     TEXT,
    is_read     BOOLEAN      NOT NULL DEFAULT FALSE,
    created_at  TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

-- Hóa đơn phí nền tảng hàng tháng, gộp theo từng Depot Owner / Factory có phát sinh giao dịch
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS transport_job_id UUID;
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS pickup_request_id UUID;
CREATE INDEX IF NOT EXISTS ix_notifications_user_created ON notifications(user_id, created_at DESC, id);

-- Khôi phục liên kết thông báo Employee cũ; giữ nguyên liên kết đã có.
-- Chỉ ghép đúng UUID trong mẫu thông báo và đúng nhân viên phụ trách đơn.
UPDATE notifications n
SET pickup_request_id = p.id
FROM pickup_requests p
WHERE n.pickup_request_id IS NULL
  AND n.user_id = p.accepted_collector_id
  AND n.title IN ('Đã gửi kết quả cân', 'Đã mở lại kết quả cân', 'Đã bàn giao cho chủ kho')
  AND n.message LIKE 'Đơn ' || p.id::text || ' · phiên bản %';

CREATE TABLE IF NOT EXISTS platform_invoices (
    id               UUID         PRIMARY KEY DEFAULT gen_random_uuid(),
    payer_id         UUID         NOT NULL REFERENCES users(id),
    period_year      INT          NOT NULL,
    period_month     INT          NOT NULL,
    total_fee_amount DECIMAL(18, 2) NOT NULL,
    status           VARCHAR(20)  NOT NULL DEFAULT 'PENDING',  -- PENDING, PAID
    paid_at          TIMESTAMPTZ,
    payment_proof_url TEXT,
    submitted_at     TIMESTAMPTZ,
    created_at       TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_platform_invoice_period UNIQUE (payer_id, period_year, period_month)
);
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS payment_proof_url TEXT;
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS submitted_at TIMESTAMPTZ;

-- RETRACK_PAYOS_COLUMNS_V1: mã đơn/link PayOS có cột riêng, không còn nhét vào payment_proof_url.
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS payos_order_code BIGINT;
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS payos_link_id TEXT;
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS payos_checkout_url TEXT;
-- Chuyển dữ liệu cũ: hóa đơn PENDING có link dạng ...?orderCode=<số> được tách sang cột mới (chạy lại không đổi gì).
UPDATE platform_invoices
   SET payos_order_code   = substring(payment_proof_url from '[?&#]orderCode=([0-9]+)$')::BIGINT,
       payos_checkout_url = regexp_replace(payment_proof_url, '[?&#]orderCode=[0-9]+$', ''),
       payment_proof_url  = NULL
 WHERE status = 'PENDING' AND payos_order_code IS NULL AND payment_proof_url ~ '[?&#]orderCode=[0-9]+$';
CREATE UNIQUE INDEX IF NOT EXISTS ux_platform_invoices_payos_order ON platform_invoices (payos_order_code) WHERE payos_order_code IS NOT NULL;

-- RETRACK_CLOSED_PERIOD_BILLING_V1: giữ bản gốc, phát hành bổ sung khi có phí đối soát muộn.
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS revision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE platform_invoices ADD COLUMN IF NOT EXISTS adjustment_of_id UUID REFERENCES platform_invoices(id);
ALTER TABLE platform_invoices DROP CONSTRAINT IF EXISTS uq_platform_invoice_period;
-- Index do EF đời cũ có thể có tên khác; chỉ bỏ index 3 cột của đúng bảng/schema đang nâng.
DO $$ DECLARE old_index REGCLASS; BEGIN
    FOR old_index IN
        SELECT i.indexrelid::regclass FROM pg_index i
        WHERE i.indrelid = 'platform_invoices'::regclass AND i.indisunique
          AND i.indnatts = 3 AND i.indpred IS NULL AND i.indexprs IS NULL
          AND NOT EXISTS (SELECT 1 FROM pg_constraint c WHERE c.conindid = i.indexrelid)
          AND (SELECT array_agg(a.attname::text ORDER BY a.attname)
               FROM unnest(i.indkey) AS k(attnum)
               JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum)
              = ARRAY['payer_id', 'period_month', 'period_year']::text[]
    LOOP EXECUTE format('DROP INDEX %s', old_index); END LOOP;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS uq_platform_invoice_revision
    ON platform_invoices(payer_id, period_year, period_month, revision);
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'platform_invoices'::regclass AND conname = 'ck_platform_invoice_revision') THEN
        ALTER TABLE platform_invoices ADD CONSTRAINT ck_platform_invoice_revision CHECK
            ((revision = 0 AND adjustment_of_id IS NULL) OR (revision > 0 AND adjustment_of_id IS NOT NULL));
    END IF;
END $$;
-- RETRACK_CLOSED_PERIOD_BILLING_V1_END

-- ===================================
-- FUNCTIONS & TRIGGERS (updated_at tự động)
-- ===================================

-- Function dùng chung cho trigger updated_at
CREATE OR REPLACE FUNCTION set_updated_at()
RETURNS TRIGGER AS $$
BEGIN
    NEW.updated_at = NOW();
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

-- Trigger cho system_configs
DROP TRIGGER IF EXISTS trg_system_configs_upd ON system_configs;
CREATE TRIGGER trg_system_configs_upd
    BEFORE UPDATE ON system_configs
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Trigger cho users
DROP TRIGGER IF EXISTS trg_users_upd ON users;
CREATE TRIGGER trg_users_upd
    BEFORE UPDATE ON users
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Trigger cho pickup_requests
DROP TRIGGER IF EXISTS trg_pickup_requests_upd ON pickup_requests;
CREATE TRIGGER trg_pickup_requests_upd
    BEFORE UPDATE ON pickup_requests
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Trigger cho inventory_batches
DROP TRIGGER IF EXISTS trg_inventory_batches_upd ON inventory_batches;
CREATE TRIGGER trg_inventory_batches_upd
    BEFORE UPDATE ON inventory_batches
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Trigger cho transport_jobs
DROP TRIGGER IF EXISTS trg_transport_jobs_upd ON transport_jobs;
CREATE TRIGGER trg_transport_jobs_upd
    BEFORE UPDATE ON transport_jobs
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Trigger cho factory_depot_partnerships
DROP TRIGGER IF EXISTS trg_partnerships_upd ON factory_depot_partnerships;
CREATE TRIGGER trg_partnerships_upd
    BEFORE UPDATE ON factory_depot_partnerships
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- ===================================
-- INDEX GỢI Ý (Performance)
-- ===================================
CREATE INDEX IF NOT EXISTS idx_users_email     ON users(email);
CREATE INDEX IF NOT EXISTS idx_users_role      ON users(role);
CREATE INDEX IF NOT EXISTS idx_pr_seller       ON pickup_requests(seller_id);
CREATE INDEX IF NOT EXISTS idx_pr_status       ON pickup_requests(status);
CREATE INDEX IF NOT EXISTS idx_pr_depot        ON pickup_requests(target_depot_id);
CREATE INDEX IF NOT EXISTS idx_ib_depot        ON inventory_batches(depot_id);
CREATE INDEX IF NOT EXISTS idx_ib_status       ON inventory_batches(status);
CREATE INDEX IF NOT EXISTS idx_tj_driver       ON transport_jobs(driver_id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_platform_transactions_source ON platform_transactions(source_type, source_id);
CREATE INDEX IF NOT EXISTS idx_audit_logs_user     ON audit_logs(user_id);
CREATE INDEX IF NOT EXISTS idx_audit_logs_entity   ON audit_logs(entity_name);
CREATE INDEX IF NOT EXISTS idx_notifications_user  ON notifications(user_id);
CREATE INDEX IF NOT EXISTS idx_pi_payer            ON platform_invoices(payer_id);
CREATE INDEX IF NOT EXISTS idx_pi_status           ON platform_invoices(status);

-- Employee: lịch sử gửi kết quả cân và bàn giao chủ kho.
CREATE TABLE IF NOT EXISTS employee_collection_events (
    id UUID PRIMARY KEY,
    pickup_request_id UUID NOT NULL REFERENCES pickup_requests(id) ON DELETE CASCADE,
    employee_id UUID NOT NULL REFERENCES users(id),
    kind VARCHAR(30) NOT NULL CHECK (kind IN ('SUBMITTED', 'HANDED_OVER', 'REOPENED')),
    revision INTEGER NOT NULL CHECK (revision >= 0),
    from_status VARCHAR(30) NOT NULL,
    to_status VARCHAR(30) NOT NULL,
    snapshot_json TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL,
    UNIQUE (pickup_request_id, kind, revision)
);
CREATE INDEX IF NOT EXISTS ix_employee_collection_events_employee_time
    ON employee_collection_events(employee_id, created_at DESC);

-- UC-64..67: chạy trên DB phát triển trước khi chạy backend mới.
-- Không tạo pickup, không thay đổi lô/chuyến hiện có. Có thể chạy lại.
-- Không mở/đóng transaction giữa file: bên gọi có thể chạy toàn bộ schema trong một transaction.
CREATE TABLE IF NOT EXISTS driver_delivery_events (
    id UUID PRIMARY KEY,
    job_id UUID NOT NULL REFERENCES transport_jobs(id) ON DELETE RESTRICT,
    driver_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    operation_id UUID NOT NULL,
    action VARCHAR(30) NOT NULL CHECK (action IN ('checkin','start','checkout','cancel','reject','incident')),
    reason VARCHAR(1000),
    image_url TEXT,
    latitude DOUBLE PRECISION,
    longitude DOUBLE PRECISION,
    accuracy_meters DOUBLE PRECISION,
    distance_meters DOUBLE PRECISION,
    location_recorded_at TIMESTAMPTZ,
    photo_taken_at TIMESTAMPTZ,
    created_at TIMESTAMPTZ NOT NULL,
    CONSTRAINT ck_driver_reason CHECK (action NOT IN ('cancel','reject','incident') OR
        (reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 10 AND 1000)),
    CONSTRAINT ck_driver_evidence CHECK (action NOT IN ('checkin','checkout') OR
        (image_url IS NOT NULL AND latitude IS NOT NULL AND longitude IS NOT NULL
         AND latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180
         AND accuracy_meters IS NOT NULL AND accuracy_meters BETWEEN 0 AND 50
         AND distance_meters IS NOT NULL AND distance_meters BETWEEN 0 AND 200
         AND location_recorded_at IS NOT NULL AND photo_taken_at IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ix_driver_delivery_operation
    ON driver_delivery_events(job_id, driver_id, operation_id);
CREATE INDEX IF NOT EXISTS ix_driver_delivery_history
    ON driver_delivery_events(job_id, driver_id, created_at DESC);

-- ===================================
-- MODULE 8: XÁC THỰC OTP & QUÊN MẬT KHẨU
-- ===================================
CREATE TABLE IF NOT EXISTS password_reset_otps (
    id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    email       VARCHAR(255) NOT NULL,
    otp_code    VARCHAR(10) NOT NULL,
    expires_at  TIMESTAMPTZ NOT NULL,
    is_used     BOOLEAN DEFAULT FALSE,
    created_at  TIMESTAMPTZ DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_password_reset_otps_email ON password_reset_otps(email);

-- RETRACK_DEPOT_STOCK_V1
-- Nhập kho đa nguồn bổ sung: giữ nguyên DONE cũ, không sao chép dữ liệu thu gom.
-- Máy cũ chỉ review/chạy khối schema cần thiết; ứng dụng không tự migrate.
CREATE TABLE IF NOT EXISTS depot_stock_receipts (
    id UUID PRIMARY KEY,
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
    created_by UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    source_type VARCHAR(40) NOT NULL CHECK (source_type IN ('EXTERNAL_PURCHASE','OPENING_BALANCE','BULK_PURCHASE')),
    reference VARCHAR(255) NOT NULL CHECK (length(btrim(reference)) > 0),
    status VARCHAR(20) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT','SUBMITTED','POSTED','REJECTED','VOIDED')),
    received_at TIMESTAMPTZ NOT NULL,
    purchase_cost NUMERIC(18,0) NOT NULL CHECK (purchase_cost >= 0),
    costs_confirmed BOOLEAN NOT NULL DEFAULT FALSE,
    request_hash VARCHAR(64) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    reviewed_at TIMESTAMPTZ,
    reviewed_by UUID REFERENCES users(id) ON DELETE RESTRICT,
    posted_at TIMESTAMPTZ,
    posted_by UUID REFERENCES users(id) ON DELETE RESTRICT,
    review_note VARCHAR(1000)
);
CREATE INDEX IF NOT EXISTS ix_depot_stock_receipts_scope ON depot_stock_receipts(depot_id, created_at DESC, id);
ALTER TABLE depot_stock_receipts ADD COLUMN IF NOT EXISTS posted_at TIMESTAMPTZ;
ALTER TABLE depot_stock_receipts ADD COLUMN IF NOT EXISTS posted_by UUID REFERENCES users(id) ON DELETE RESTRICT;
ALTER TABLE depot_stock_receipts DROP CONSTRAINT IF EXISTS depot_stock_receipts_status_check;
ALTER TABLE depot_stock_receipts ADD CONSTRAINT depot_stock_receipts_status_check
    CHECK (status IN ('DRAFT','SUBMITTED','POSTED','REJECTED','VOIDED'));
CREATE TABLE IF NOT EXISTS depot_stock_lines (
    id UUID PRIMARY KEY,
    receipt_id UUID NOT NULL REFERENCES depot_stock_receipts(id) ON DELETE CASCADE,
    kind VARCHAR(20) NOT NULL CHECK (kind IN ('MATERIAL','REUSABLE')),
    material_type VARCHAR(100), name VARCHAR(255) NOT NULL,
    unit VARCHAR(10) NOT NULL,
    quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0),
    reference_price NUMERIC(18,0) NOT NULL CHECK (reference_price >= 0),
    direct_cost NUMERIC(18,0) NOT NULL CHECK (direct_cost >= 0),
    allocated_cost NUMERIC(18,0) CHECK (allocated_cost >= 0),
    condition_note VARCHAR(1000), position INTEGER NOT NULL,
    UNIQUE(receipt_id, position),
    CHECK ((kind = 'MATERIAL' AND unit = 'kg' AND material_type IS NOT NULL) OR
        (kind = 'REUSABLE' AND unit IN ('cái','bộ') AND material_type IS NULL AND quantity = trunc(quantity)))
);
CREATE TABLE IF NOT EXISTS depot_stock_expenses (
    id UUID PRIMARY KEY, receipt_id UUID NOT NULL REFERENCES depot_stock_receipts(id) ON DELETE CASCADE,
    category VARCHAR(30) NOT NULL, description VARCHAR(255) NOT NULL,
    amount NUMERIC(18,0) NOT NULL CHECK (amount >= 0)
);
CREATE TABLE IF NOT EXISTS depot_reuse_sales (
    id UUID PRIMARY KEY, line_id UUID NOT NULL REFERENCES depot_stock_lines(id) ON DELETE RESTRICT,
    quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0 AND quantity = trunc(quantity)),
    unit_price NUMERIC(18,0) NOT NULL CHECK (unit_price >= 0),
    selling_cost NUMERIC(18,0) NOT NULL CHECK (selling_cost >= 0),
    note VARCHAR(1000) NOT NULL, created_by UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_depot_reuse_sales_line ON depot_reuse_sales(line_id);
CREATE TABLE IF NOT EXISTS depot_batch_cost_sources (
    id UUID PRIMARY KEY, batch_id UUID NOT NULL REFERENCES inventory_batches(id) ON DELETE CASCADE,
    source_id UUID NOT NULL, source_type VARCHAR(20) NOT NULL CHECK (source_type IN ('PICKUP','RECEIPT')),
    source_label VARCHAR(255) NOT NULL,
    quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0), unit_cost NUMERIC(30,9) CHECK (unit_cost >= 0),
    UNIQUE(batch_id, source_type, source_id)
);
CREATE INDEX IF NOT EXISTS ix_depot_batch_cost_source ON depot_batch_cost_sources(source_type, source_id);
ALTER TABLE depot_batch_cost_sources ALTER COLUMN unit_cost TYPE NUMERIC(30,9);
CREATE TABLE IF NOT EXISTS depot_batch_expenses (
    id UUID PRIMARY KEY, batch_id UUID NOT NULL REFERENCES inventory_batches(id) ON DELETE CASCADE,
    description VARCHAR(255) NOT NULL, amount NUMERIC(18,0) NOT NULL CHECK (amount >= 0),
    created_by UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_depot_batch_expenses_batch ON depot_batch_expenses(batch_id, created_at);

-- RETRACK_DEPOT_VERIFICATION_V1: hồ sơ riêng tư; không tự duyệt các kho đang có.
CREATE TABLE IF NOT EXISTS depot_stock_cost_adjustments (
    id UUID PRIMARY KEY, line_id UUID NOT NULL REFERENCES depot_stock_lines(id) ON DELETE CASCADE,
    kind VARCHAR(30) NOT NULL CHECK (kind IN ('ADDITIONAL_COST','CONFIRM_BASE_COST')),
    amount NUMERIC(18,0) NOT NULL, reason VARCHAR(1000) NOT NULL CHECK (length(btrim(reason)) > 0),
    created_by UUID NOT NULL REFERENCES users(id), created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_stock_cost_adjustments_line_date ON depot_stock_cost_adjustments(line_id, created_at, id);
CREATE UNIQUE INDEX IF NOT EXISTS ix_stock_cost_base_once ON depot_stock_cost_adjustments(line_id) WHERE kind = 'CONFIRM_BASE_COST';
CREATE TABLE IF NOT EXISTS depot_cost_reconciliations (
    id UUID PRIMARY KEY, sequence_no BIGINT GENERATED BY DEFAULT AS IDENTITY UNIQUE,
    adjustment_id UUID NOT NULL REFERENCES depot_stock_cost_adjustments(id) ON DELETE CASCADE,
    batch_source_id UUID REFERENCES depot_batch_cost_sources(id) ON DELETE CASCADE,
    reuse_sale_id UUID REFERENCES depot_reuse_sales(id) ON DELETE CASCADE,
    unit_cost NUMERIC(30,9) CHECK (unit_cost >= 0), created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK ((batch_source_id IS NULL) <> (reuse_sale_id IS NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS ix_cost_reconcile_source ON depot_cost_reconciliations(adjustment_id, batch_source_id) WHERE batch_source_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ix_cost_reconcile_sale ON depot_cost_reconciliations(adjustment_id, reuse_sale_id) WHERE reuse_sale_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_cost_reconcile_source_seq ON depot_cost_reconciliations(batch_source_id, sequence_no DESC);
CREATE INDEX IF NOT EXISTS ix_cost_reconcile_sale_seq ON depot_cost_reconciliations(reuse_sale_id, sequence_no DESC);
ALTER TABLE depot_reuse_sales ADD COLUMN IF NOT EXISTS unit_cost NUMERIC(30,9);
-- Dữ liệu cũ có vốn gốc bất biến: lưu snapshot; không tự xác định vốn cho dòng còn thiếu.
UPDATE depot_reuse_sales x SET unit_cost = l.allocated_cost / l.quantity
FROM depot_stock_lines l WHERE l.id = x.line_id AND x.unit_cost IS NULL AND l.allocated_cost IS NOT NULL;
-- Mốc nhận hàng bất biến cho FIFO; đơn cũ thiếu event dùng updated_at làm mốc ước tính.
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS stock_received_at TIMESTAMPTZ;
-- Backfill không được làm trigger thay updated_at của đơn cũ sang ngày nâng cấp.
DO $fifo_backfill$
DECLARE restore_trigger BOOLEAN;
BEGIN
    SELECT EXISTS(SELECT 1 FROM pg_trigger WHERE tgrelid = 'pickup_requests'::regclass
        AND tgname = 'trg_pickup_requests_upd' AND tgenabled = 'O') INTO restore_trigger;
    IF restore_trigger THEN ALTER TABLE pickup_requests DISABLE TRIGGER trg_pickup_requests_upd; END IF;
    UPDATE pickup_requests p SET stock_received_at = COALESCE(
        (SELECT MIN(e.created_at) FROM employee_collection_events e WHERE e.pickup_request_id = p.id AND e.kind = 'HANDED_OVER'), p.updated_at)
    WHERE p.status = 'DONE' AND p.stock_received_at IS NULL;
    IF restore_trigger THEN ALTER TABLE pickup_requests ENABLE TRIGGER trg_pickup_requests_upd; END IF;
END;
$fifo_backfill$;
-- Thống nhất kg đến 0,001 từ nguồn thu gom/phiếu nhập tới lô và cân Factory.
ALTER TABLE pickup_request_items ALTER COLUMN weight_kg TYPE NUMERIC(18,3);
ALTER TABLE inventory_batches ALTER COLUMN declared_weight_kg TYPE NUMERIC(18,3);
ALTER TABLE inventory_batches ALTER COLUMN actual_weight_kg TYPE NUMERIC(18,3);
ALTER TABLE batch_quality_checks ALTER COLUMN actual_weight_kg TYPE NUMERIC(18,3);
ALTER TABLE batch_quality_checks ALTER COLUMN gross_weight_kg TYPE NUMERIC(18,3);
ALTER TABLE batch_quality_checks ALTER COLUMN tare_weight_kg TYPE NUMERIC(18,3);
ALTER TABLE factory_demands ALTER COLUMN required_weight_kg TYPE NUMERIC(18,3);

ALTER TABLE depots ADD COLUMN IF NOT EXISTS verification_status VARCHAR(20) NOT NULL DEFAULT 'UNVERIFIED';
CREATE TABLE IF NOT EXISTS depot_verification_submissions (
    id UUID PRIMARY KEY, depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE CASCADE,
    status VARCHAR(20) NOT NULL CHECK (status IN ('SUBMITTED','APPROVED','REJECTED')),
    note VARCHAR(2000) NOT NULL DEFAULT '', depot_name VARCHAR(255) NOT NULL, depot_address TEXT NOT NULL, tax_code TEXT,
    submitted_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    reviewed_at TIMESTAMPTZ, reviewed_by UUID REFERENCES users(id), review_reason VARCHAR(2000)
);
CREATE UNIQUE INDEX IF NOT EXISTS ix_depot_verification_pending ON depot_verification_submissions(depot_id) WHERE status = 'SUBMITTED';
CREATE INDEX IF NOT EXISTS ix_depot_verification_queue ON depot_verification_submissions(submitted_at DESC, id);
CREATE TABLE IF NOT EXISTS depot_verification_documents (
    id UUID PRIMARY KEY, submission_id UUID NOT NULL REFERENCES depot_verification_submissions(id) ON DELETE CASCADE,
    name VARCHAR(150) NOT NULL, content_type VARCHAR(50) NOT NULL,
    content BYTEA NOT NULL CHECK (octet_length(content) BETWEEN 1 AND 2097152)
);
-- RETRACK_DEPOT_VERIFICATION_DOCUMENTS_V2_BEGIN
-- Tương thích hồ sơ cũ; không suy diễn loại giấy tờ từ tên tệp.
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS kind VARCHAR(20) NOT NULL DEFAULT 'LEGACY'
    CHECK (kind IN ('LEGACY','REGISTRATION','DEPOT_PHOTO','SUPPORTING'));
-- RETRACK_DEPOT_VERIFICATION_DOCUMENTS_V2_END
-- RETRACK_DEPOT_VERIFICATION_SCANNING_V1_BEGIN
-- Hồ sơ cũ chưa được quét: không gán trạng thái sạch theo đuôi/chữ ký tệp.
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS scan_status VARCHAR(20) NOT NULL DEFAULT 'NOT_SCANNED'
    CHECK (scan_status IN ('NOT_SCANNED','CLEAN'));
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS scanned_at TIMESTAMPTZ;
-- RETRACK_DEPOT_VERIFICATION_SCANNING_V1_END
-- RETRACK_DEPOT_PRIVATE_CLOUD_V1_BEGIN
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS storage_provider VARCHAR(20) NOT NULL DEFAULT 'DATABASE';
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS storage_key VARCHAR(200);
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS byte_size INTEGER;
ALTER TABLE depot_verification_documents ADD COLUMN IF NOT EXISTS content_sha256 VARCHAR(64);
ALTER TABLE depot_verification_documents DROP CONSTRAINT IF EXISTS depot_verification_documents_content_check;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'depot_verification_documents'::regclass
        AND conname = 'ck_depot_verification_storage') THEN
        ALTER TABLE depot_verification_documents ADD CONSTRAINT ck_depot_verification_storage CHECK (
            (storage_provider = 'DATABASE' AND storage_key IS NULL AND octet_length(content) BETWEEN 1 AND 2097152
                AND (byte_size IS NULL OR byte_size = octet_length(content)))
            OR
            (storage_provider = 'CLOUDINARY' AND storage_key IS NOT NULL AND octet_length(content) = 0
                AND byte_size IS NOT NULL AND byte_size BETWEEN 1 AND 2097152
                AND content_sha256 IS NOT NULL AND content_sha256 ~ '^[A-F0-9]{64}$')
        );
    END IF;
END $$;
-- RETRACK_DEPOT_PRIVATE_CLOUD_V1_END
-- RETRACK_DEPOT_QUERY_INDEXES_V1_BEGIN
-- Đo EXPLAIN ANALYZE trước/sau trên fixture riêng; không đưa BYTEA vào index.
-- DB đang có tải lớn: xem db/README.md để tạo CONCURRENTLY ngoài transaction.
CREATE INDEX IF NOT EXISTS ix_inventory_batches_depot_newest ON inventory_batches(depot_id, created_at DESC, id);
CREATE INDEX IF NOT EXISTS ix_depot_verification_history ON depot_verification_submissions(depot_id, submitted_at DESC, id);
CREATE INDEX IF NOT EXISTS ix_depot_verification_documents_submission ON depot_verification_documents(submission_id);
-- RETRACK_DEPOT_QUERY_INDEXES_V1_END
-- RETRACK_DEPOT_OPERATIONS_V1
CREATE TABLE IF NOT EXISTS depot_incident_followups (
    id UUID PRIMARY KEY, event_id UUID NOT NULL REFERENCES driver_delivery_events(id) ON DELETE CASCADE,
    status VARCHAR(20) NOT NULL CHECK (status IN ('NOTED','CONTACTING','CLOSED')),
    note VARCHAR(1000) NOT NULL CHECK (length(btrim(note)) > 0), created_by UUID NOT NULL REFERENCES users(id),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_depot_incident_followups_event_date ON depot_incident_followups(event_id, created_at DESC, id);
-- RETRACK_LIQUIDATION_V1: phiên trả giá trọn lô, lịch sử giá bất biến và thỏa thuận ngoài app.
CREATE TABLE IF NOT EXISTS liquidation_lots (
    id UUID PRIMARY KEY, seller_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    title VARCHAR(255) NOT NULL, description VARCHAR(5000) NOT NULL, scope_details VARCHAR(3000) NOT NULL,
    collection_terms VARCHAR(2000) NOT NULL, public_area VARCHAR(255) NOT NULL,
    address VARCHAR(1000) NOT NULL, contact_phone VARCHAR(20) NOT NULL,
    image_urls TEXT[] NOT NULL DEFAULT '{}',
    survey_start TIMESTAMPTZ NOT NULL, survey_end TIMESTAMPTZ NOT NULL,
    bidding_start TIMESTAMPTZ NOT NULL, original_end TIMESTAMPTZ NOT NULL, bidding_end TIMESTAMPTZ NOT NULL,
    collection_deadline TIMESTAMPTZ NOT NULL,
    starting_price NUMERIC(18,0) NOT NULL CHECK (starting_price > 0),
    bid_increment NUMERIC(18,0) NOT NULL CHECK (bid_increment > 0),
    highest_price NUMERIC(18,0), highest_bid_id UUID, bid_count INTEGER NOT NULL DEFAULT 0 CHECK (bid_count >= 0),
    status VARCHAR(20) NOT NULL CHECK (status IN ('PUBLISHED','AWARDED','NO_SALE','CANCELLED')),
    cancel_reason VARCHAR(1000), request_hash VARCHAR(64) NOT NULL, created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (survey_start < survey_end AND survey_end <= bidding_start AND bidding_start < original_end
        AND original_end <= bidding_end AND bidding_end <= original_end + INTERVAL '10 minutes'
        AND original_end + INTERVAL '10 minutes' <= collection_deadline)
);
-- DB tạo trước 28/11/2026 dùng dấu < (từ chối đúng mốc 10 phút): thay ràng buộc cũ, chạy lại nhiều lần vẫn an toàn.
DO $liquidation_deadline$
DECLARE old_name text;
BEGIN
    FOR old_name IN SELECT conname FROM pg_constraint
        WHERE conrelid = 'liquidation_lots'::regclass AND contype = 'c'
          AND pg_get_constraintdef(oid) LIKE '%< collection_deadline%'
    LOOP
        EXECUTE format('ALTER TABLE liquidation_lots DROP CONSTRAINT %I', old_name);
        ALTER TABLE liquidation_lots ADD CONSTRAINT ck_liquidation_lots_schedule CHECK (survey_start < survey_end AND survey_end <= bidding_start
            AND bidding_start < original_end AND original_end <= bidding_end AND bidding_end <= original_end + INTERVAL '10 minutes'
            AND original_end + INTERVAL '10 minutes' <= collection_deadline);
    END LOOP;
END
$liquidation_deadline$;
CREATE INDEX IF NOT EXISTS ix_liquidation_closing ON liquidation_lots(status, bidding_end);
CREATE INDEX IF NOT EXISTS ix_liquidation_seller ON liquidation_lots(seller_id, created_at DESC);
CREATE TABLE IF NOT EXISTS liquidation_participations (
    id UUID PRIMARY KEY, lot_id UUID NOT NULL REFERENCES liquidation_lots(id) ON DELETE CASCADE,
    owner_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
    registered_at TIMESTAMPTZ NOT NULL DEFAULT NOW(), survey_declared_at TIMESTAMPTZ,
    UNIQUE(lot_id, owner_id)
);
CREATE TABLE IF NOT EXISTS liquidation_bids (
    id UUID PRIMARY KEY, lot_id UUID NOT NULL REFERENCES liquidation_lots(id) ON DELETE CASCADE,
    owner_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
    amount NUMERIC(18,0) NOT NULL CHECK (amount > 0), created_at TIMESTAMPTZ NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_liquidation_bid_history ON liquidation_bids(lot_id, owner_id, created_at DESC, id);
CREATE TABLE IF NOT EXISTS liquidation_agreements (
    id UUID PRIMARY KEY, lot_id UUID NOT NULL UNIQUE REFERENCES liquidation_lots(id) ON DELETE RESTRICT,
    winning_bid_id UUID NOT NULL UNIQUE REFERENCES liquidation_bids(id) ON DELETE RESTRICT,
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
    buyer_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    amount NUMERIC(18,0) NOT NULL CHECK (amount > 0), payment_reference VARCHAR(255),
    payment_reported_at TIMESTAMPTZ, payment_confirmed_at TIMESTAMPTZ,
    owner_collected_at TIMESTAMPTZ, seller_handed_over_at TIMESTAMPTZ,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (payment_confirmed_at IS NULL OR payment_reported_at IS NOT NULL),
    CHECK ((owner_collected_at IS NULL AND seller_handed_over_at IS NULL) OR payment_confirmed_at IS NOT NULL)
);
ALTER TABLE depot_stock_receipts ADD COLUMN IF NOT EXISTS bulk_agreement_id UUID
    REFERENCES liquidation_agreements(id) ON DELETE RESTRICT;
CREATE UNIQUE INDEX IF NOT EXISTS ix_receipt_active_bulk_agreement ON depot_stock_receipts(bulk_agreement_id)
    WHERE bulk_agreement_id IS NOT NULL AND status NOT IN ('VOIDED','REJECTED');



-- RETRACK_LIQUIDATION_DEPOSIT_V1: hợp đồng đặt cọc điện tử cho lô thanh lý; tiền cọc chuyển ngoài hệ thống.
-- Lô/thỏa thuận cũ giữ deposit = 0 nên luồng cũ không đổi.
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS deposit_percent NUMERIC(5,2) NOT NULL DEFAULT 0;
ALTER TABLE liquidation_lots DROP CONSTRAINT IF EXISTS ck_liquidation_deposit_percent;
ALTER TABLE liquidation_lots ADD CONSTRAINT ck_liquidation_deposit_percent CHECK (deposit_percent >= 0 AND deposit_percent <= 50);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS deposit_amount NUMERIC(18,0) NOT NULL DEFAULT 0;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS seller_signed_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS buyer_signed_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS deposit_reference VARCHAR(255);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS deposit_reported_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS deposit_confirmed_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements DROP CONSTRAINT IF EXISTS ck_liquidation_deposit_flow;
ALTER TABLE liquidation_agreements ADD CONSTRAINT ck_liquidation_deposit_flow CHECK (
    deposit_amount >= 0 AND deposit_amount < amount
    AND (deposit_reported_at IS NULL OR (seller_signed_at IS NOT NULL AND buyer_signed_at IS NOT NULL))
    AND (deposit_confirmed_at IS NULL OR deposit_reported_at IS NOT NULL)
    AND (payment_reported_at IS NULL OR deposit_amount = 0 OR deposit_confirmed_at IS NOT NULL));

-- RETRACK_LIQUIDATION_ESIGN_V1: ký điện tử (DocuSign) hợp đồng đặt cọc thanh lý; chạy lại nhiều lần an toàn.
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS esign_envelope_id TEXT;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS esign_status VARCHAR(20);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS payment_proof_url VARCHAR(1000);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS esign_terms_hash VARCHAR(64);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS esign_sent_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS esign_completed_at TIMESTAMPTZ;
CREATE UNIQUE INDEX IF NOT EXISTS ux_liquidation_agreements_esign_envelope ON liquidation_agreements (esign_envelope_id) WHERE esign_envelope_id IS NOT NULL;

-- RETRACK_DEPOT_NOTIFICATIONS_V1: tương thích thông báo Employee/Driver đã có.
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS depot_id UUID;
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS batch_id UUID;
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS category VARCHAR(30) NOT NULL DEFAULT 'SYSTEM';
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS target_type VARCHAR(30);
ALTER TABLE notifications ADD COLUMN IF NOT EXISTS target_id UUID;
CREATE INDEX IF NOT EXISTS ix_notifications_depot_unread ON notifications(user_id, depot_id, is_read, created_at DESC, id);

-- RETRACK_AUTH_OTP_V1: luồng quên mật khẩu xác thực OTP
CREATE TABLE IF NOT EXISTS password_reset_otps (
    id UUID PRIMARY KEY,
    email VARCHAR(255) NOT NULL,
    otp_code VARCHAR(10) NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL,
    is_used BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_password_reset_otps_email ON password_reset_otps(email, created_at DESC);

-- RETRACK_EMPLOYEE_DISPATCH_BEGIN
CREATE TABLE IF NOT EXISTS employee_collection_areas (
    id UUID PRIMARY KEY,
    depot_id UUID NOT NULL REFERENCES depots(id),
    name VARCHAR(120) NOT NULL,
    latitude DOUBLE PRECISION NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude DOUBLE PRECISION NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    radius_meters DOUBLE PRECISION NOT NULL CHECK (radius_meters BETWEEN 100 AND 20000),
    is_active BOOLEAN NOT NULL DEFAULT true
);
CREATE TABLE IF NOT EXISTS employee_dispatch_shifts (
    id UUID PRIMARY KEY,
    area_id UUID NOT NULL REFERENCES employee_collection_areas(id),
    employee_id UUID NOT NULL REFERENCES users(id),
    starts_at TIMESTAMPTZ NOT NULL,
    ends_at TIMESTAMPTZ NOT NULL,
    availability VARCHAR(20) NOT NULL CHECK (availability IN ('AVAILABLE','FULL','STOPPED')),
    reason VARCHAR(1000),
    vehicle VARCHAR(20) NOT NULL CHECK (vehicle IN ('motorcycle','car','truck')),
    capacity_kg NUMERIC(10,2) NOT NULL CHECK (capacity_kg > 0 AND capacity_kg <= 20000),
    max_pending_orders INTEGER NOT NULL CHECK (max_pending_orders BETWEEN 1 AND 50),
    updated_at TIMESTAMPTZ NOT NULL,
    CHECK (ends_at > starts_at AND ends_at <= starts_at + interval '24 hours'),
    CHECK (availability = 'AVAILABLE' OR (reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 10 AND 1000))
);
CREATE INDEX IF NOT EXISTS ix_dispatch_shift_employee ON employee_dispatch_shifts(employee_id, starts_at, ends_at);
-- RETRACK_AUTO_DISPATCH_DAY_V1_BEGIN
-- DB đang dùng: chạy riêng khối này trước khi triển khai backend, không chọn seed.
ALTER TABLE employee_dispatch_shifts ADD COLUMN IF NOT EXISTS is_automatic BOOLEAN NOT NULL DEFAULT false;
-- RETRACK_AUTO_DISPATCH_DAY_V1_END
CREATE TABLE IF NOT EXISTS employee_dispatch_queue (
    pickup_id UUID PRIMARY KEY REFERENCES pickup_requests(id) ON DELETE CASCADE,
    reason TEXT NOT NULL,
    updated_at TIMESTAMPTZ NOT NULL
);
CREATE TABLE IF NOT EXISTS employee_dispatch_events (
    id UUID PRIMARY KEY,
    pickup_id UUID NOT NULL REFERENCES pickup_requests(id) ON DELETE CASCADE,
    from_employee_id UUID REFERENCES users(id),
    to_employee_id UUID REFERENCES users(id),
    shift_id UUID REFERENCES employee_dispatch_shifts(id),
    reason TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_dispatch_event_pickup ON employee_dispatch_events(pickup_id, created_at);
CREATE INDEX IF NOT EXISTS ix_dispatch_pickup_pending ON pickup_requests(status, preferred_datetime, id);

-- Ảnh vẫn bắt buộc; GPS có thể thiếu và không bị chặn vì khoảng cách/sai số.
ALTER TABLE pickup_checkins ALTER COLUMN latitude DROP NOT NULL;
ALTER TABLE pickup_checkins ALTER COLUMN longitude DROP NOT NULL;
ALTER TABLE pickup_checkins ALTER COLUMN accuracy_meters DROP NOT NULL;
ALTER TABLE pickup_checkins ALTER COLUMN distance_meters DROP NOT NULL;
ALTER TABLE pickup_checkins ALTER COLUMN location_recorded_at DROP NOT NULL;
-- Tên constraint có thể khác nhau giữa bootstrap và schema cũ: chỉ thay kiểm tra hai cột này.
DO $constraints$
DECLARE c record;
BEGIN
    FOR c IN SELECT conname FROM pg_constraint
        WHERE conrelid = 'pickup_checkins'::regclass AND contype = 'c'
          AND (pg_get_constraintdef(oid) LIKE '%accuracy_meters%' OR pg_get_constraintdef(oid) LIKE '%distance_meters%')
    LOOP EXECUTE format('ALTER TABLE pickup_checkins DROP CONSTRAINT %I', c.conname); END LOOP;
END $constraints$;
ALTER TABLE pickup_checkins ADD CONSTRAINT ck_pickup_optional_accuracy CHECK (accuracy_meters >= 0 AND accuracy_meters < 'Infinity'::float8);
ALTER TABLE pickup_checkins ADD CONSTRAINT ck_pickup_optional_distance CHECK (distance_meters >= 0 AND distance_meters < 'Infinity'::float8);
ALTER TABLE driver_delivery_events DROP CONSTRAINT IF EXISTS ck_driver_evidence;
ALTER TABLE driver_delivery_events ADD CONSTRAINT ck_driver_evidence CHECK (
    action NOT IN ('checkin','checkout') OR
    (image_url IS NOT NULL AND length(btrim(image_url)) > 0 AND photo_taken_at IS NOT NULL));
-- RETRACK_EMPLOYEE_DISPATCH_END

-- RETRACK_DEPOT_BUYING_PRICES_V1_BEGIN
CREATE TABLE IF NOT EXISTS depot_buying_prices (
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE CASCADE,
    material_type VARCHAR(100) NOT NULL CHECK (material_type IN
      ('PET','HDPE','PVC','PAPER','CARDBOARD','ALUMINUM','IRON','STEEL','COPPER','ELECTRONIC_WASTE','OTHER')),
    price_per_kg NUMERIC(18,0) NOT NULL CHECK (price_per_kg > 0 AND price_per_kg <= 1000000000),
    condition_note VARCHAR(500) NOT NULL DEFAULT '',
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (depot_id, material_type)
);
-- RETRACK_DEPOT_BUYING_PRICES_V1_END

-- RETRACK_BUYER_FEES_V1_BEGIN
-- Đơn/lô đã có giữ chính sách cũ và tiền đã chốt. Code tạo mới ghi BUYER_SEPARATE_V1.
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS fee_policy VARCHAR(40) NOT NULL DEFAULT 'LEGACY_SELLER_DEDUCTION_V1';
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS fee_policy VARCHAR(40) NOT NULL DEFAULT 'LEGACY_SELLER_DEDUCTION_V1';
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS fee_percentage_snapshot NUMERIC(5,2);
ALTER TABLE platform_transactions ADD COLUMN IF NOT EXISTS fee_policy VARCHAR(40) NOT NULL DEFAULT 'LEGACY_SELLER_DEDUCTION_V1';
DO $$
DECLARE table_name TEXT;
BEGIN
    FOREACH table_name IN ARRAY ARRAY['pickup_requests', 'inventory_batches', 'platform_transactions'] LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = table_name::regclass AND conname = 'ck_' || table_name || '_fee_policy') THEN
            EXECUTE format('ALTER TABLE %I ADD CONSTRAINT %I CHECK (fee_policy IN (''LEGACY_SELLER_DEDUCTION_V1'', ''BUYER_SEPARATE_V1''))', table_name, 'ck_' || table_name || '_fee_policy');
        END IF;
    END LOOP;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventory_batches'::regclass AND conname = 'ck_batch_fee_snapshot') THEN
        ALTER TABLE inventory_batches ADD CONSTRAINT ck_batch_fee_snapshot CHECK (
            (fee_percentage_snapshot IS NULL OR fee_percentage_snapshot BETWEEN 0 AND 100)
            AND (fee_policy <> 'BUYER_SEPARATE_V1' OR fee_percentage_snapshot IS NOT NULL));
    END IF;
END $$;
-- RETRACK_BUYER_FEES_V1_END

-- Bổ sung thông báo cho đề nghị chấm dứt đang chờ Factory từ dữ liệu trước khi có nút chuông.
-- Chạy lại an toàn: chỉ tạo khi chưa có thông báo của đúng lần đề nghị hiện tại.
INSERT INTO notifications (id, user_id, depot_id, category, target_type, target_id, title, message, is_read, created_at)
SELECT gen_random_uuid(), f.owner_id, p.depot_id, 'FACTORY', 'PARTNERS', p.depot_id,
       'Vựa đề nghị chấm dứt hợp đồng',
       'Hợp đồng ' || COALESCE(p.contract_code, p.id::text) || ' có đề nghị chấm dứt từ chủ vựa. Mở Vựa đối tác để xem lý do và phản hồi.',
       FALSE, NOW()
FROM factory_depot_partnerships p
JOIN factories f ON f.id = p.factory_id
JOIN depots d ON d.id = p.depot_id
WHERE p.termination_status = 'PENDING_FACTORY'
  AND p.termination_requested_by = d.owner_id
  AND p.termination_requested_at IS NOT NULL
  AND NOT EXISTS (
      SELECT 1 FROM notifications n
      WHERE n.user_id = f.owner_id AND n.depot_id = p.depot_id
        AND n.target_type = 'PARTNERS' AND n.title = 'Vựa đề nghị chấm dứt hợp đồng'
        AND n.created_at >= p.termination_requested_at
  );

-- RETRACK_BATCH_SETTLEMENT_APPROVAL_V1: lô cũ giữ phiên bản 0, lô tạo từ API mới là 1.
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_workflow_version INTEGER NOT NULL DEFAULT 0;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_revision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_proposed_at TIMESTAMPTZ;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_approved_at TIMESTAMPTZ;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_approved_by UUID REFERENCES users(id);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS settlement_decision_reason VARCHAR(2000);
CREATE TABLE IF NOT EXISTS batch_workflow_events (
 id UUID PRIMARY KEY, batch_id UUID NOT NULL REFERENCES inventory_batches(id) ON DELETE RESTRICT,
 actor_id UUID NOT NULL REFERENCES users(id), action VARCHAR(50) NOT NULL,
 from_status VARCHAR(50) NOT NULL, to_status VARCHAR(50) NOT NULL, revision INTEGER NOT NULL DEFAULT 0,
 note VARCHAR(2000), snapshot_json TEXT NOT NULL DEFAULT '{}', created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
ALTER TABLE batch_workflow_events ADD COLUMN IF NOT EXISTS price_per_kg NUMERIC(18,2);
ALTER TABLE batch_workflow_events ADD COLUMN IF NOT EXISTS net_amount NUMERIC(18,2);
CREATE INDEX IF NOT EXISTS ix_batch_workflow_events_batch_created ON batch_workflow_events(batch_id,created_at DESC,id);
-- RETRACK_BATCH_SETTLEMENT_APPROVAL_V1_END
-- RETRACK_DEMAND_ORIGIN_V1: giữ nguồn nhu cầu, không đổi giá hoặc trạng thái lô cũ.
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS source_demand_id UUID;
DO $demand_origin$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'inventory_batches'::regclass AND conname = 'fk_batch_source_demand') THEN
        ALTER TABLE inventory_batches ADD CONSTRAINT fk_batch_source_demand FOREIGN KEY (source_demand_id) REFERENCES factory_demands(id);
    END IF;
END $demand_origin$;
CREATE INDEX IF NOT EXISTS ix_batches_source_demand ON inventory_batches(source_demand_id) WHERE source_demand_id IS NOT NULL;
-- RETRACK_DEMAND_ORIGIN_V1_END

-- RETRACK_BATCH_QUALITY_RESOLUTION_V1_BEGIN
-- Chỉ trả lại nguồn tồn khi kho xác nhận nhận đủ lô, không tự hoàn từ QC từ chối.
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_handed_over_at TIMESTAMPTZ;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_handover_proof_url TEXT;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_handover_reference VARCHAR(200);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_handover_note VARCHAR(2000);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_received_at TIMESTAMPTZ;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_received_by UUID;
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_receipt_reference VARCHAR(200);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS return_receipt_note VARCHAR(2000);
ALTER TABLE inventory_batches DROP CONSTRAINT IF EXISTS ck_batch_return_receipt;
ALTER TABLE inventory_batches ADD CONSTRAINT ck_batch_return_receipt CHECK
    (return_received_at IS NULL OR (return_handed_over_at IS NOT NULL AND return_handover_proof_url IS NOT NULL AND return_received_by IS NOT NULL AND return_receipt_reference IS NOT NULL));
-- RETRACK_BATCH_QUALITY_RESOLUTION_V1_END

-- RETRACK_MONEY_V1_BEGIN
-- KHÔNG CÒN DÙNG: thu - chi qua sàn (luồng này đã gỡ khỏi ứng dụng; bảng được giữ để không mất dữ liệu cũ).
-- Chạy lại nhiều lần an toàn. Tiền VND dùng DECIMAL(18,0).
-- Quy ước dòng REFUND: gross và commission luôn >= 0 (độ lớn). Khi tính kỳ chi, dòng REFUND bị TRỪ khỏi gross
-- và commission của nó được CỘNG LẠI (sàn hoàn hoa hồng tương ứng). Mỗi lần hoàn một phần có refund_key riêng.

-- Cấu hình ngân hàng cho chi tiền: payOS bắt buộc mã BIN 6 số của ngân hàng nhận.
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_bin VARCHAR(6);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_status VARCHAR(30);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_verified_at TIMESTAMPTZ;
ALTER TABLE users DROP CONSTRAINT IF EXISTS ck_users_bank_status;
ALTER TABLE users ADD CONSTRAINT ck_users_bank_status CHECK (bank_status IS NULL OR bank_status IN ('PENDING_VERIFICATION', 'VERIFIED', 'REJECTED'));

-- Khoản thu vào sàn: mỗi nguồn chỉ có tối đa một khoản thu PENDING/PAID.
CREATE TABLE IF NOT EXISTS money_collections (
    id                 UUID           PRIMARY KEY DEFAULT gen_random_uuid(),
    flow               VARCHAR(30)    NOT NULL,
    source_type        VARCHAR(40)    NOT NULL,
    source_id          UUID           NOT NULL,
    payer_id           UUID           NOT NULL REFERENCES users(id),
    payee_id           UUID           NOT NULL REFERENCES users(id),
    amount             DECIMAL(18, 0) NOT NULL,
    status             VARCHAR(20)    NOT NULL DEFAULT 'PENDING',
    payos_order_code   BIGINT,
    payos_checkout_url TEXT,
    payos_link_id      TEXT,
    paid_at            TIMESTAMPTZ,
    received_amount    DECIMAL(18, 0),
    created_at         TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    updated_at         TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    CONSTRAINT ck_money_collections_flow CHECK (flow IN ('PICKUP', 'BATCH', 'LIQUIDATION_DEPOSIT', 'LIQUIDATION_BALANCE')),
    CONSTRAINT ck_money_collections_source CHECK (source_type IN ('PICKUP_REQUEST', 'INVENTORY_BATCH', 'LIQUIDATION_AGREEMENT')),
    CONSTRAINT ck_money_collections_status CHECK (status IN ('PENDING', 'PAID', 'EXPIRED', 'CANCELLED', 'REFUNDING', 'REFUNDED')),
    CONSTRAINT ck_money_collections_amount CHECK (amount > 0 AND (received_amount IS NULL OR received_amount >= 0))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_money_collections_order_code ON money_collections(payos_order_code) WHERE payos_order_code IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_money_collections_active_source ON money_collections(flow, source_id) WHERE status IN ('PENDING', 'PAID');
CREATE INDEX IF NOT EXISTS ix_money_collections_payer ON money_collections(payer_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_money_collections_payee ON money_collections(payee_id, created_at DESC);

-- Kỳ chi trả cho một người nhận (tạo trước payable_lines vì dòng sổ cái tham chiếu tới đây).
CREATE TABLE IF NOT EXISTS payout_runs (
    id             UUID           PRIMARY KEY DEFAULT gen_random_uuid(),
    code           VARCHAR(40)    NOT NULL,
    payee_id       UUID           NOT NULL REFERENCES users(id),
    period_start   TIMESTAMPTZ    NOT NULL,
    period_end     TIMESTAMPTZ    NOT NULL,
    gross          DECIMAL(18, 0) NOT NULL DEFAULT 0,
    commission     DECIMAL(18, 0) NOT NULL DEFAULT 0,
    refund_amount  DECIMAL(18, 0) NOT NULL DEFAULT 0,
    carried_debt   DECIMAL(18, 0) NOT NULL DEFAULT 0,
    net            DECIMAL(18, 0) NOT NULL DEFAULT 0,   -- có thể âm: kỳ CARRIED mang nợ sang kỳ sau
    status         VARCHAR(20)    NOT NULL DEFAULT 'PENDING',
    provider       VARCHAR(20)    NOT NULL DEFAULT 'SIMULATED',
    provider_ref   VARCHAR(100),
    gateway_status VARCHAR(40),
    fail_reason    TEXT,
    bank_snapshot  JSONB,
    approved_by    UUID           REFERENCES users(id),
    approved_at    TIMESTAMPTZ,
    created_by     UUID           REFERENCES users(id),   -- NULL nếu do hệ thống tự chạy
    created_at     TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    paid_at        TIMESTAMPTZ,
    version        INT            NOT NULL DEFAULT 0,
    CONSTRAINT ck_payout_runs_period CHECK (period_start < period_end),
    CONSTRAINT ck_payout_runs_amounts CHECK (gross >= 0 AND commission >= 0 AND refund_amount >= 0 AND carried_debt >= 0),
    CONSTRAINT ck_payout_runs_status CHECK (status IN ('PENDING', 'AWAITING_APPROVAL', 'PROCESSING', 'PAID', 'FAILED', 'UNKNOWN', 'HELD', 'DEFERRED', 'CARRIED', 'SETTLED')),
    CONSTRAINT ck_payout_runs_provider CHECK (provider IN ('SIMULATED', 'PAYOS')),
    CONSTRAINT uq_payout_runs_code UNIQUE (code),
    CONSTRAINT uq_payout_runs_period UNIQUE (payee_id, period_start, period_end)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_payout_runs_provider_ref ON payout_runs(provider_ref) WHERE provider_ref IS NOT NULL AND provider_ref <> '';
CREATE INDEX IF NOT EXISTS ix_payout_runs_status ON payout_runs(status, created_at DESC);

-- Sổ cái phải chi. Duy nhất (source_type, source_id, kind, COALESCE(refund_key, '')):
--   SALE: refund_key NULL  => mỗi nguồn đúng một dòng bán trong toàn hệ thống.
--   REFUND: refund_key bắt buộc => nhiều lần hoàn một phần, mỗi lần một khóa (retry cùng khóa là no-op).
CREATE TABLE IF NOT EXISTS payable_lines (
    id              UUID           PRIMARY KEY DEFAULT gen_random_uuid(),
    collection_id   UUID           NOT NULL REFERENCES money_collections(id),
    payee_id        UUID           NOT NULL REFERENCES users(id),
    flow            VARCHAR(30)    NOT NULL,
    source_type     VARCHAR(40)    NOT NULL,
    source_id       UUID           NOT NULL,
    kind            VARCHAR(10)    NOT NULL DEFAULT 'SALE',
    refund_key      VARCHAR(100),
    gross           DECIMAL(18, 0) NOT NULL,
    commission_rate DECIMAL(7, 4)  NOT NULL,
    commission      DECIMAL(18, 0) NOT NULL,
    state           VARCHAR(20)    NOT NULL DEFAULT 'HELD',
    available_at    TIMESTAMPTZ    NOT NULL,
    payout_id       UUID           REFERENCES payout_runs(id),
    created_at      TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    CONSTRAINT ck_payable_lines_flow CHECK (flow IN ('PICKUP', 'BATCH', 'LIQUIDATION')),
    CONSTRAINT ck_payable_lines_source CHECK (source_type IN ('PICKUP_REQUEST', 'INVENTORY_BATCH', 'LIQUIDATION_AGREEMENT')),
    CONSTRAINT ck_payable_lines_kind CHECK (kind IN ('SALE', 'REFUND')),
    CONSTRAINT ck_payable_lines_refund_key CHECK ((kind = 'REFUND' AND refund_key IS NOT NULL AND refund_key <> '') OR (kind = 'SALE' AND refund_key IS NULL)),
    CONSTRAINT ck_payable_lines_amounts CHECK (gross >= 0 AND commission >= 0 AND commission <= gross),
    CONSTRAINT ck_payable_lines_rate CHECK (commission_rate >= 0 AND commission_rate <= 100),
    CONSTRAINT ck_payable_lines_state CHECK (state IN ('HELD', 'AVAILABLE', 'IN_PAYOUT', 'PAID', 'REVERSED')),
    CONSTRAINT ck_payable_lines_payout CHECK (payout_id IS NULL OR state IN ('IN_PAYOUT', 'PAID'))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_payable_lines_source_kind ON payable_lines(source_type, source_id, kind, COALESCE(refund_key, ''));
CREATE INDEX IF NOT EXISTS ix_payable_lines_payee_state ON payable_lines(payee_id, state, available_at);
CREATE INDEX IF NOT EXISTS ix_payable_lines_collection ON payable_lines(collection_id);
CREATE INDEX IF NOT EXISTS ix_payable_lines_payout ON payable_lines(payout_id) WHERE payout_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_payable_lines_held_due ON payable_lines(available_at) WHERE state = 'HELD';

-- Hoa hồng riêng theo người nhận và dòng tiền (ghi đè mặc định commission.default.<FLOW> trong system_configs).
CREATE TABLE IF NOT EXISTS payee_commissions (
    user_id    UUID          NOT NULL REFERENCES users(id),
    flow       VARCHAR(30)   NOT NULL,
    rate       DECIMAL(7, 4) NOT NULL,
    updated_by UUID          REFERENCES users(id),
    updated_at TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    PRIMARY KEY (user_id, flow),
    CONSTRAINT ck_payee_commissions_flow CHECK (flow IN ('PICKUP', 'BATCH', 'LIQUIDATION')),
    CONSTRAINT ck_payee_commissions_rate CHECK (rate >= 0 AND rate <= 100)
);

-- Công tắc tự chi từng người nhận.
CREATE TABLE IF NOT EXISTS payee_payout_settings (
    user_id      UUID        PRIMARY KEY REFERENCES users(id),
    auto_enabled BOOLEAN     NOT NULL DEFAULT TRUE,
    updated_at   TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Cấu hình mặc định (không ghi đè giá trị Admin đã đặt). money.mode = LEGACY: chưa đổi luồng hiện có.
-- Tỷ lệ hoa hồng mặc định dưới đây là GIÁ TRỊ TẠM, nhóm cần chốt (docs mục 11).
INSERT INTO system_configs (config_key, config_value, description) VALUES
    ('money.mode', 'LEGACY', 'LEGACY = luồng chuyển khoản hiện có; PLATFORM = thu/chi qua sàn'),
    ('commission.default.PICKUP', '3', 'Hoa hồng mặc định (%) dòng thu mua phế liệu (tạm)'),
    ('commission.default.BATCH', '2', 'Hoa hồng mặc định (%) dòng bán lô cho nhà máy (tạm)'),
    ('commission.default.LIQUIDATION', '5', 'Hoa hồng mặc định (%) dòng thanh lý (tạm)'),
    ('payout.auto_enabled', 'false', 'Bật chi tự động theo lịch'),
    ('payout.schedule', 'DAILY', 'DAILY hoặc WEEKLY'),
    ('payout.hold_minutes', '1440', 'Thời gian giữ tiền trước khi được chi (phút)'),
    ('payout.min_amount', '50000', 'Số chi tối thiểu mỗi kỳ (VND)'),
    ('payout.auto_max_amount', '5000000', 'Trên mức này kỳ chi cần Admin duyệt (VND)'),
    ('payout.provider', 'SIMULATED', 'SIMULATED hoặc PAYOS'),
    ('payout.test_enabled', 'false', 'Cho phép Admin chuyển thử số nhỏ'),
    ('payout.test_max_amount', '10000', 'Số tiền tối đa mỗi lần chuyển thử (VND)')
ON CONFLICT (config_key) DO NOTHING;
-- RETRACK_MONEY_V1_END

-- RETRACK_MONEY_V3_BEGIN
-- Thu vào sàn (giai đoạn 2): lịch sử mã đơn PayOS của khoản thu, bất thường khi thu tiền, mã đơn đã thanh toán.
-- Chạy lại nhiều lần an toàn. Chỉ THÊM cột/bảng, không đổi ràng buộc của khối V1.
ALTER TABLE money_collections ADD COLUMN IF NOT EXISTS paid_order_code BIGINT;

-- Mọi mã đơn PayOS từng cấp cho một khoản thu (kể cả link đã hết hạn): tiền về muộn trên link cũ vẫn truy ra khoản thu.
-- Mã đơn không trùng platform_invoices.payos_order_code (kiểm tra ở tầng ứng dụng khi cấp mã).
CREATE TABLE IF NOT EXISTS money_collection_orders (
    order_code    BIGINT      PRIMARY KEY,
    collection_id UUID        NOT NULL REFERENCES money_collections(id),
    created_at    TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_money_collection_orders_collection ON money_collection_orders(collection_id);

-- Bất thường khi thu tiền cần Admin hoàn tay: trả thiếu, trả dư, tiền về muộn sau khi hết hạn/hủy, trả trùng, nguồn đã đổi trạng thái.
-- Duy nhất (collection_id, kind, reference): webhook/đối soát gửi lại không tạo thêm dòng.
CREATE TABLE IF NOT EXISTS money_collection_anomalies (
    id              UUID           PRIMARY KEY DEFAULT gen_random_uuid(),
    collection_id   UUID           NOT NULL REFERENCES money_collections(id),
    order_code      BIGINT,
    kind            VARCHAR(30)    NOT NULL,
    received_amount DECIMAL(18, 0) NOT NULL,
    expected_amount DECIMAL(18, 0) NOT NULL,
    refund_amount   DECIMAL(18, 0) NOT NULL DEFAULT 0,
    reference       VARCHAR(100)   NOT NULL,
    status          VARCHAR(20)    NOT NULL DEFAULT 'OPEN',
    note            TEXT,
    created_at      TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    resolved_at     TIMESTAMPTZ,
    resolved_by     UUID           REFERENCES users(id),
    CONSTRAINT ck_money_anomalies_kind CHECK (kind IN ('UNDERPAID', 'OVERPAID', 'LATE_PAYMENT', 'DUPLICATE_PAYMENT', 'SOURCE_MISMATCH')),
    CONSTRAINT ck_money_anomalies_status CHECK (status IN ('OPEN', 'RESOLVED')),
    CONSTRAINT ck_money_anomalies_amounts CHECK (received_amount >= 0 AND expected_amount >= 0 AND refund_amount >= 0),
    CONSTRAINT uq_money_anomalies_ref UNIQUE (collection_id, kind, reference)
);
CREATE INDEX IF NOT EXISTS ix_money_anomalies_open ON money_collection_anomalies(created_at DESC) WHERE status = 'OPEN';
-- RETRACK_MONEY_V3_END

-- RETRACK_MONEY_V2_BEGIN
-- KHÔNG CÒN DÙNG: engine chi qua sàn (luồng này đã gỡ khỏi ứng dụng; bảng được giữ để không mất dữ liệu cũ). Chạy lại nhiều lần an toàn.
-- Thời điểm đổi tài khoản ngân hàng gần nhất: kỳ chi bị giữ (HELD) trong payout.bank_change_hold_hours sau khi đổi.
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_changed_at TIMESTAMPTZ;
-- Số lần gửi lệnh chi của kỳ: khóa idempotency là code (lần 1) hoặc code-N (lần N, chỉ tăng sau lỗi rõ ràng).
ALTER TABLE payout_runs ADD COLUMN IF NOT EXISTS attempt INT NOT NULL DEFAULT 1;
ALTER TABLE payout_runs ADD COLUMN IF NOT EXISTS last_attempt_at TIMESTAMPTZ;
ALTER TABLE payout_runs DROP CONSTRAINT IF EXISTS ck_payout_runs_attempt;
ALTER TABLE payout_runs ADD CONSTRAINT ck_payout_runs_attempt CHECK (attempt >= 1);
CREATE INDEX IF NOT EXISTS ix_payout_runs_payee_period ON payout_runs(payee_id, period_end DESC);
INSERT INTO system_configs (config_key, config_value, description) VALUES
    ('payout.bank_change_hold_hours', '24', 'Giữ kỳ chi sau khi người nhận đổi tài khoản ngân hàng (giờ)')
ON CONFLICT (config_key) DO NOTHING;
-- RETRACK_MONEY_V2_END

-- RETRACK_MONEY_V4_BEGIN
-- Hoàn tiền cho người trả vào sàn + Admin duyệt/từ chối tài khoản ngân hàng. Chạy lại nhiều lần an toàn. Không xóa/đổi đối tượng cũ.
-- Tài khoản ngân hàng: không còn thời gian giữ; mọi thay đổi chờ Admin duyệt (PENDING_VERIFICATION), Admin có thể từ chối (REJECTED) kèm lý do.
-- (Cột users.bank_changed_at và khóa system_configs payout.bank_change_hold_hours của V2 được giữ nguyên nhưng không còn được đọc.)
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_reject_reason TEXT;
ALTER TABLE users DROP CONSTRAINT IF EXISTS ck_users_bank_status;
ALTER TABLE users ADD CONSTRAINT ck_users_bank_status CHECK (bank_status IS NULL OR bank_status IN ('PENDING_VERIFICATION', 'VERIFIED', 'REJECTED'));

-- Lệnh hoàn tiền: tiền đi từ tài khoản chi của sàn về tài khoản ngân hàng của người trả (payer).
CREATE TABLE IF NOT EXISTS money_refunds (
    id              UUID           PRIMARY KEY DEFAULT gen_random_uuid(),
    code            VARCHAR(40)    NOT NULL,
    collection_id   UUID           NOT NULL REFERENCES money_collections(id),
    anomaly_id      UUID           REFERENCES money_collection_anomalies(id),
    payer_id        UUID           NOT NULL REFERENCES users(id),
    kind            VARCHAR(20)    NOT NULL,
    amount          DECIMAL(18, 0) NOT NULL,
    reason          TEXT           NOT NULL DEFAULT '',
    status          VARCHAR(20)    NOT NULL DEFAULT 'PENDING',
    provider        VARCHAR(20)    NOT NULL DEFAULT 'SIMULATED',
    provider_ref    VARCHAR(100),
    gateway_status  VARCHAR(40),
    fail_reason     TEXT,
    attempt         INT            NOT NULL DEFAULT 1,
    last_attempt_at TIMESTAMPTZ,
    bank_snapshot   JSONB,
    created_by      UUID           REFERENCES users(id),
    approved_by     UUID           REFERENCES users(id),
    approved_at     TIMESTAMPTZ,
    paid_at         TIMESTAMPTZ,
    version         INT            NOT NULL DEFAULT 0,
    created_at      TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    updated_at      TIMESTAMPTZ    NOT NULL DEFAULT NOW(),
    CONSTRAINT ck_money_refunds_kind CHECK (kind IN ('EXCESS', 'DUPLICATE', 'LATE', 'FULL', 'PARTIAL')),
    CONSTRAINT ck_money_refunds_status CHECK (status IN ('PENDING', 'AWAITING_APPROVAL', 'PROCESSING', 'PAID', 'FAILED', 'UNKNOWN', 'MANUAL_PAID', 'CANCELLED')),
    CONSTRAINT ck_money_refunds_amount CHECK (amount > 0),
    CONSTRAINT ck_money_refunds_attempt CHECK (attempt >= 1),
    CONSTRAINT ck_money_refunds_provider CHECK (provider IN ('SIMULATED', 'PAYOS'))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_money_refunds_code ON money_refunds(code);
CREATE UNIQUE INDEX IF NOT EXISTS ux_money_refunds_provider_ref ON money_refunds(provider_ref) WHERE provider_ref IS NOT NULL AND provider_ref <> '';
-- Một bất thường chỉ có một lệnh hoàn còn hiệu lực (bị hủy hoặc thất bại thì được tạo lại).
CREATE UNIQUE INDEX IF NOT EXISTS ux_money_refunds_anomaly_active ON money_refunds(anomaly_id) WHERE anomaly_id IS NOT NULL AND status NOT IN ('CANCELLED', 'FAILED');
CREATE INDEX IF NOT EXISTS ix_money_refunds_collection ON money_refunds(collection_id);
CREATE INDEX IF NOT EXISTS ix_money_refunds_payer ON money_refunds(payer_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_money_refunds_status ON money_refunds(status, created_at DESC);
-- RETRACK_MONEY_V4_END

-- RETRACK_DEPOT_SUBSCRIPTION_V1_BEGIN
-- Mô hình kinh doanh mới: chỉ bán gói quản lý kho. Không sửa snapshot phí/tiền hàng cũ.
INSERT INTO system_configs(config_key, config_value, description) VALUES
 ('BUSINESS_MODEL', 'DEPOT_SUBSCRIPTION', 'Chỉ thu tiền gói quản lý Depot; tiền hàng hai bên tự thanh toán'),
 ('SUBSCRIPTION_MONTHLY_PRICE', '199000', 'Giá một tháng lịch cho một kho; đơn cũ giữ snapshot')
ON CONFLICT (config_key) DO NOTHING;

CREATE TABLE IF NOT EXISTS depot_subscriptions (
 depot_id UUID PRIMARY KEY REFERENCES depots(id) ON DELETE RESTRICT,
 trial_started_at TIMESTAMPTZ, trial_ends_at TIMESTAMPTZ, paid_until TIMESTAMPTZ,
 updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
 CONSTRAINT ck_depot_subscription_trial CHECK ((trial_started_at IS NULL AND trial_ends_at IS NULL)
   OR (trial_started_at IS NOT NULL AND trial_ends_at > trial_started_at))
);
-- Dải mã riêng, nằm trong số nguyên an toàn của JavaScript và tách bộ sinh mã tiền hàng/phí cũ.
CREATE SEQUENCE IF NOT EXISTS depot_subscription_order_code_seq START 8000000000000000 MAXVALUE 8900000000000000;
CREATE TABLE IF NOT EXISTS depot_subscription_orders (
 id UUID PRIMARY KEY, depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
 payer_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
 amount NUMERIC(18,0) NOT NULL CHECK (amount BETWEEN 1000 AND 10000000),
 status VARCHAR(20) NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING','PAID','CANCELLED')),
 order_code BIGINT NOT NULL UNIQUE CHECK (order_code > 0 AND order_code <= 9007199254740991),
 checkout_url TEXT, provider_started_at TIMESTAMPTZ, last_checked_at TIMESTAMPTZ, proof_url TEXT, payment_reference VARCHAR(255),
 created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(), paid_at TIMESTAMPTZ, period_start TIMESTAMPTZ, period_end TIMESTAMPTZ,
 approved_by UUID REFERENCES users(id) ON DELETE RESTRICT,
 review_note VARCHAR(1000),
 CONSTRAINT ck_subscription_paid CHECK (status <> 'PAID' OR (paid_at IS NOT NULL AND period_start IS NOT NULL AND period_end > period_start))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_subscription_pending ON depot_subscription_orders(depot_id) WHERE status = 'PENDING';
ALTER TABLE depot_subscription_orders ADD COLUMN IF NOT EXISTS last_checked_at TIMESTAMPTZ;
ALTER TABLE depot_subscription_orders ADD COLUMN IF NOT EXISTS review_note VARCHAR(1000);
CREATE INDEX IF NOT EXISTS ix_subscription_depot_created ON depot_subscription_orders(depot_id, created_at DESC, id);
CREATE INDEX IF NOT EXISTS ix_subscription_paid ON depot_subscription_orders(paid_at, id) WHERE status = 'PAID';
CREATE INDEX IF NOT EXISTS ix_subscription_payos_pending ON depot_subscription_orders((last_checked_at IS NOT NULL), last_checked_at, created_at, id) WHERE status = 'PENDING' AND provider_started_at IS NOT NULL;
-- Owner chủ động bấm Bắt đầu dùng thử một lần/kho. Chạy SQL không tự bắt đầu/kéo dài gói.
-- RETRACK_DEPOT_SUBSCRIPTION_V1_END

-- Các bên tự thanh toán trực tiếp. Dòng cũ NULL được hiểu là chuyển khoản như trước.
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS payment_method VARCHAR(20);
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS payment_reference VARCHAR(255);
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS payment_method VARCHAR(20);

-- RETRACK_LIQUIDATION_V2: phiên thanh lý nhiều hạng mục, trả giá theo đơn giá từng hạng mục.
-- Dùng lại liquidation_lots làm phiên (format_version = 2); V1 giữ nguyên dữ liệu và luật cũ.
-- Tiền mua = đơn giá trúng x số lượng Seller đã đăng; chốt ngay khi đóng phiên, không cọc qua RETRACK.
-- Mỗi kho thắng có một thỏa thuận (liquidation_agreements format_version = 2) để nối luồng thanh toán/bàn giao/nhập kho sẵn có.
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS format_version SMALLINT NOT NULL DEFAULT 1;
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS extension_count SMALLINT NOT NULL DEFAULT 0;
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS collection_window_hours INTEGER;
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS closed_at TIMESTAMPTZ;
ALTER TABLE liquidation_lots DROP CONSTRAINT IF EXISTS ck_liquidation_lot_version;
ALTER TABLE liquidation_lots ADD CONSTRAINT ck_liquidation_lot_version CHECK (
    format_version IN (1, 2) AND extension_count BETWEEN 0 AND 5
    AND (format_version = 1 OR (collection_window_hours BETWEEN 24 AND 1440 AND deposit_percent = 0)));
CREATE INDEX IF NOT EXISTS ix_liquidation_v2_closing ON liquidation_lots(bidding_end, id) WHERE format_version = 2 AND status = 'PUBLISHED';

CREATE TABLE IF NOT EXISTS liquidation_items (
    id UUID PRIMARY KEY, lot_id UUID NOT NULL REFERENCES liquidation_lots(id) ON DELETE CASCADE,
    position SMALLINT NOT NULL CHECK (position BETWEEN 1 AND 20),
    kind VARCHAR(20) NOT NULL CHECK (kind IN ('MATERIAL','USED_GOODS')),
    material_code VARCHAR(30), name VARCHAR(255) NOT NULL, description VARCHAR(1000) NOT NULL,
    unit VARCHAR(10) NOT NULL CHECK (unit IN ('kg','cai','bo')),
    quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0),
    starting_unit_price NUMERIC(18,0) NOT NULL CHECK (starting_unit_price > 0),
    bid_increment NUMERIC(18,0) NOT NULL CHECK (bid_increment > 0),
    highest_unit_price NUMERIC(18,0), highest_bid_id UUID,
    bid_count INTEGER NOT NULL DEFAULT 0 CHECK (bid_count >= 0),
    status VARCHAR(10) NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','WON','UNSOLD')),
    UNIQUE (lot_id, position),
    CHECK ((kind = 'MATERIAL' AND unit = 'kg') OR (kind = 'USED_GOODS' AND unit IN ('cai','bo') AND quantity = TRUNC(quantity))),
    CHECK ((highest_bid_id IS NULL) = (highest_unit_price IS NULL))
);
CREATE TABLE IF NOT EXISTS liquidation_participation_items (
    participation_id UUID NOT NULL REFERENCES liquidation_participations(id) ON DELETE CASCADE,
    item_id UUID NOT NULL REFERENCES liquidation_items(id) ON DELETE CASCADE,
    registered_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (participation_id, item_id)
);
CREATE TABLE IF NOT EXISTS liquidation_item_bids (
    id UUID PRIMARY KEY, lot_id UUID NOT NULL REFERENCES liquidation_lots(id) ON DELETE CASCADE,
    item_id UUID NOT NULL REFERENCES liquidation_items(id) ON DELETE CASCADE,
    owner_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
    unit_price NUMERIC(18,0) NOT NULL CHECK (unit_price > 0),
    created_at TIMESTAMPTZ NOT NULL, extended_end TIMESTAMPTZ
);
CREATE INDEX IF NOT EXISTS ix_liquidation_item_bid_history ON liquidation_item_bids(item_id, created_at DESC, id);
CREATE INDEX IF NOT EXISTS ix_liquidation_item_bid_owner ON liquidation_item_bids(item_id, owner_id, depot_id, created_at DESC);

-- Thỏa thuận: V1 giữ đúng một thỏa thuận/lô và bắt buộc winning_bid_id; V2 một thỏa thuận cho mỗi kho thắng trong phiên.
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS format_version SMALLINT NOT NULL DEFAULT 1;
ALTER TABLE liquidation_agreements ALTER COLUMN winning_bid_id DROP NOT NULL;
DO $liquidation_v2_unique$
DECLARE c RECORD;
BEGIN
    FOR c IN SELECT con.conname FROM pg_constraint con
        WHERE con.conrelid = 'liquidation_agreements'::regclass AND con.contype = 'u'
          AND con.conkey = ARRAY[(SELECT attnum FROM pg_attribute WHERE attrelid = 'liquidation_agreements'::regclass AND attname = 'lot_id')]::smallint[]
    LOOP EXECUTE format('ALTER TABLE liquidation_agreements DROP CONSTRAINT %I', c.conname); END LOOP;
END $liquidation_v2_unique$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_liquidation_agreement_v1_lot ON liquidation_agreements(lot_id) WHERE format_version = 1;
CREATE UNIQUE INDEX IF NOT EXISTS ux_liquidation_agreement_v2_depot ON liquidation_agreements(lot_id, depot_id) WHERE format_version = 2;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS abandon_reported_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS abandon_reported_by UUID REFERENCES users(id) ON DELETE RESTRICT;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS abandon_reason VARCHAR(1000);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS resolution VARCHAR(20);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS resolution_note VARCHAR(1000);
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS resolved_at TIMESTAMPTZ;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS resolved_by UUID REFERENCES users(id) ON DELETE RESTRICT;
ALTER TABLE liquidation_agreements DROP CONSTRAINT IF EXISTS ck_liquidation_agreement_version;
ALTER TABLE liquidation_agreements ADD CONSTRAINT ck_liquidation_agreement_version CHECK (
    (format_version = 1 AND winning_bid_id IS NOT NULL)
    OR (format_version = 2 AND winning_bid_id IS NULL AND deposit_amount = 0));
ALTER TABLE liquidation_agreements DROP CONSTRAINT IF EXISTS ck_liquidation_agreement_abandon;
ALTER TABLE liquidation_agreements ADD CONSTRAINT ck_liquidation_agreement_abandon CHECK (
    (abandon_reported_at IS NULL) = (abandon_reported_by IS NULL)
    AND (abandon_reported_at IS NULL) = (abandon_reason IS NULL)
    AND (resolution IS NULL OR resolution IN ('CONTINUE','CANCELLED'))
    AND (resolution IS NULL) = (resolved_at IS NULL)
    AND (resolution IS NULL) = (resolved_by IS NULL)
    AND (resolution IS NULL OR abandon_reported_at IS NOT NULL));
CREATE INDEX IF NOT EXISTS ix_liquidation_agreement_disputes ON liquidation_agreements(abandon_reported_at, id) WHERE abandon_reported_at IS NOT NULL;
CREATE TABLE IF NOT EXISTS liquidation_agreement_items (
    id UUID PRIMARY KEY, agreement_id UUID NOT NULL REFERENCES liquidation_agreements(id) ON DELETE RESTRICT,
    item_id UUID NOT NULL UNIQUE REFERENCES liquidation_items(id) ON DELETE RESTRICT,
    winning_bid_id UUID NOT NULL UNIQUE REFERENCES liquidation_item_bids(id) ON DELETE RESTRICT,
    name VARCHAR(255) NOT NULL, unit VARCHAR(10) NOT NULL, quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0),
    unit_price NUMERIC(18,0) NOT NULL CHECK (unit_price > 0), amount NUMERIC(18,0) NOT NULL CHECK (amount > 0)
);
CREATE INDEX IF NOT EXISTS ix_liquidation_agreement_items_agreement ON liquidation_agreement_items(agreement_id);
-- RETRACK_LIQUIDATION_V2_END

-- RETRACK_SUBSCRIPTION_REFUND_V1: yêu cầu hoàn tiền gói quản lý Depot do Admin duyệt.
-- Tách "đã duyệt" với "đã chuyển tiền hoàn thật"; lưu số tiền, lý do, người duyệt, chứng từ và lịch sử (audit_logs).
-- Hoàn kỳ chưa bắt đầu chỉ rút đúng kỳ đó (period_revoked_at), không xóa các kỳ khác. Tiền hàng không đi qua bảng này.
ALTER TABLE depot_subscription_orders ADD COLUMN IF NOT EXISTS period_revoked_at TIMESTAMPTZ;
CREATE TABLE IF NOT EXISTS depot_subscription_refunds (
 id UUID PRIMARY KEY,
 order_id UUID NOT NULL REFERENCES depot_subscription_orders(id) ON DELETE RESTRICT,
 depot_id UUID NOT NULL REFERENCES depots(id) ON DELETE RESTRICT,
 kind VARCHAR(30) NOT NULL CHECK (kind IN ('DUPLICATE_OR_EXCESS','SHORT_PAYMENT','UNUSED_PERIOD','SERVICE_ERROR','LATE_PAYMENT')),
 status VARCHAR(20) NOT NULL DEFAULT 'REQUESTED' CHECK (status IN ('REQUESTED','APPROVED','REJECTED','REFUNDED')),
 requested_by UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
 requested_role VARCHAR(10) NOT NULL CHECK (requested_role IN ('OWNER','ADMIN')),
 requested_at TIMESTAMPTZ NOT NULL,
 requested_amount NUMERIC(18,0) NOT NULL CHECK (requested_amount BETWEEN 1 AND 10000000),
 reason VARCHAR(1000) NOT NULL, evidence_url TEXT, evidence_reference VARCHAR(255),
 approved_amount NUMERIC(18,0) CHECK (approved_amount BETWEEN 1 AND 10000000),
 decided_by UUID REFERENCES users(id) ON DELETE RESTRICT, decided_at TIMESTAMPTZ, decision_note VARCHAR(1000),
 refunded_by UUID REFERENCES users(id) ON DELETE RESTRICT, refunded_at TIMESTAMPTZ,
 refund_reference VARCHAR(255), refund_proof_url TEXT,
 period_revoked BOOLEAN NOT NULL DEFAULT FALSE,
 CONSTRAINT ck_subscription_refund_flow CHECK (
   (status = 'REQUESTED' AND decided_at IS NULL AND approved_amount IS NULL AND refunded_at IS NULL)
   OR (status = 'REJECTED' AND decided_at IS NOT NULL AND decided_by IS NOT NULL AND decision_note IS NOT NULL AND approved_amount IS NULL AND refunded_at IS NULL)
   OR (status = 'APPROVED' AND decided_at IS NOT NULL AND decided_by IS NOT NULL AND approved_amount IS NOT NULL AND refunded_at IS NULL)
   OR (status = 'REFUNDED' AND decided_at IS NOT NULL AND approved_amount IS NOT NULL AND refunded_at IS NOT NULL AND refunded_by IS NOT NULL AND refund_reference IS NOT NULL)),
 CONSTRAINT ck_subscription_refund_amount CHECK (approved_amount IS NULL OR approved_amount <= requested_amount),
 CONSTRAINT ck_subscription_refund_period CHECK (NOT period_revoked OR (kind = 'UNUSED_PERIOD' AND status IN ('APPROVED','REFUNDED')))
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_subscription_refund_open ON depot_subscription_refunds(order_id) WHERE status = 'REQUESTED';
CREATE INDEX IF NOT EXISTS ix_subscription_refunds_status ON depot_subscription_refunds(status, requested_at DESC, id);
CREATE INDEX IF NOT EXISTS ix_subscription_refunds_depot ON depot_subscription_refunds(depot_id, requested_at DESC, id);
-- RETRACK_SUBSCRIPTION_REFUND_V1_END

-- RETRACK_SHIPPING_BEGIN
-- Vận chuyển lô: chạy khối này trên DB hiện có trước khi triển khai code.
-- Không seed hoặc sửa dữ liệu lô/tiền cũ. Giao dịch do file nâng cấp bao ngoài.
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS shipping_method varchar(16) NOT NULL DEFAULT 'INTERNAL';
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS shipping_quote_id uuid;
CREATE TABLE IF NOT EXISTS shipping_quotes (
 id uuid PRIMARY KEY, owner_id uuid NOT NULL REFERENCES users(id), depot_id uuid NOT NULL REFERENCES depots(id),
 factory_id uuid NOT NULL REFERENCES factories(id), material_type text NOT NULL, weight_kg numeric NOT NULL CHECK(weight_kg>0),
 method varchar(16) NOT NULL CHECK(method IN ('INTERNAL','EXTERNAL')), provider varchar(32) NOT NULL, service_type text NOT NULL,
 provider_quote_id text NOT NULL, amount numeric NOT NULL CHECK(amount>=0), factor numeric NOT NULL CHECK(factor>0 AND factor<=1),
 estimated_cost numeric NOT NULL CHECK(estimated_cost>=0), distance_km numeric NOT NULL CHECK(distance_km>=0), currency varchar(8) NOT NULL,
 snapshot_json text NOT NULL, provider_json text NOT NULL, created_at timestamptz NOT NULL, expires_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_shipping_quotes_depot ON shipping_quotes(depot_id,created_at);
CREATE TABLE IF NOT EXISTS external_shipments (
 id uuid PRIMARY KEY, batch_id uuid NOT NULL REFERENCES inventory_batches(id), quote_id uuid NOT NULL REFERENCES shipping_quotes(id),
 operation_id uuid NOT NULL UNIQUE, provider varchar(32) NOT NULL, provider_order_id text, status varchar(32) NOT NULL,
 share_link text, amount numeric NOT NULL CHECK(amount>=0), currency varchar(8) NOT NULL, contact_json text NOT NULL,
 last_error text, last_checked_at timestamptz NOT NULL, last_webhook_at timestamptz,
 created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_external_shipping_order ON external_shipments(provider,provider_order_id) WHERE provider_order_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_external_shipping_active_batch ON external_shipments(batch_id)
 WHERE status NOT IN ('COMPLETED','CANCELED','REJECTED','EXPIRED');
CREATE INDEX IF NOT EXISTS ix_external_shipping_poll ON external_shipments(status,last_checked_at);
CREATE TABLE IF NOT EXISTS shipping_events (
 id uuid PRIMARY KEY, shipment_id uuid NOT NULL REFERENCES external_shipments(id), status varchar(32) NOT NULL,
 source varchar(32) NOT NULL, created_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_shipping_events_shipment ON shipping_events(shipment_id,created_at);
-- RETRACK_SHIPPING_END

-- RETRACK_PICKUP_SCHEDULE_V2_BEGIN
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS collection_date date;
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS preferred_end_datetime timestamptz;
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS requires_owner_review boolean NOT NULL DEFAULT false;
ALTER TABLE pickup_requests ADD COLUMN IF NOT EXISTS dispatch_review_reason text;
CREATE INDEX IF NOT EXISTS ix_pickup_dispatch_date ON pickup_requests(collection_date,status) WHERE requires_owner_review=false;
-- RETRACK_PICKUP_SCHEDULE_V2_END

-- RETRACK_HANDOVER_QUANTITY_V1_BEGIN
-- Phiên cũ giữ tiền theo lượng đăng. Chỉ ứng dụng tạo phiên mới chọn chính sách chốt bàn giao.
ALTER TABLE liquidation_lots ADD COLUMN IF NOT EXISTS pricing_basis VARCHAR(40) NOT NULL DEFAULT 'POSTED_QUANTITY';
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS pricing_basis VARCHAR(40) NOT NULL DEFAULT 'POSTED_QUANTITY';
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS handover_revision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE liquidation_agreements ADD COLUMN IF NOT EXISTS handover_status VARCHAR(20) NOT NULL DEFAULT 'NONE';
CREATE TABLE IF NOT EXISTS liquidation_handovers (
 id UUID PRIMARY KEY,
 agreement_id UUID NOT NULL REFERENCES liquidation_agreements(id) ON DELETE RESTRICT,
 revision INTEGER NOT NULL CHECK (revision > 0),
 status VARCHAR(20) NOT NULL CHECK (status IN ('PENDING','CONFIRMED','REJECTED','SUPERSEDED')),
 request_hash VARCHAR(64) NOT NULL,
 amount NUMERIC(18,0) NOT NULL CHECK (amount > 0 AND amount <= 1000000000000),
 note VARCHAR(1000), proposed_by UUID NOT NULL, created_at TIMESTAMPTZ NOT NULL,
 decision_note VARCHAR(1000), decided_by UUID, decided_at TIMESTAMPTZ,
 UNIQUE(agreement_id,revision)
);
CREATE TABLE IF NOT EXISTS liquidation_handover_lines (
 id UUID PRIMARY KEY,
 handover_id UUID NOT NULL REFERENCES liquidation_handovers(id) ON DELETE CASCADE,
 agreement_item_id UUID NOT NULL REFERENCES liquidation_agreement_items(id) ON DELETE RESTRICT,
 quantity NUMERIC(18,3) NOT NULL CHECK (quantity > 0),
 unit_price NUMERIC(18,0) NOT NULL CHECK (unit_price > 0),
 amount NUMERIC(18,0) NOT NULL CHECK (amount > 0),
 UNIQUE(handover_id,agreement_item_id)
);
ALTER TABLE depot_stock_receipts ADD COLUMN IF NOT EXISTS source_revision VARCHAR(512);
ALTER TABLE depot_stock_lines ADD COLUMN IF NOT EXISTS agreement_item_id UUID REFERENCES liquidation_agreement_items(id) ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS ix_depot_stock_lines_agreement_item ON depot_stock_lines(agreement_item_id) WHERE agreement_item_id IS NOT NULL;
-- RETRACK_HANDOVER_QUANTITY_V1_END

-- RETRACK_SUBSCRIPTION_AUTO_REFUND_V1_BEGIN
-- Hoàn tiền GÓI Depot tự động qua chi hộ (payOS hoặc mô phỏng) sau khi Admin duyệt. CHỈ tiền gói; không thu chi tiền hàng qua sàn.
-- Chạy lại nhiều lần an toàn; không sửa dữ liệu cũ: yêu cầu hoàn đã có giữ payout_status NULL (chuyển tay như trước).
-- Tài khoản nhận tiền: cột ngân hàng của users (chủ kho nhập, mọi thay đổi chờ Admin duyệt, không có thời gian chờ).
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_name VARCHAR(255);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_account_number VARCHAR(100);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_account_name VARCHAR(255);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_bin VARCHAR(6);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_status VARCHAR(30);
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_verified_at TIMESTAMPTZ;
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_changed_at TIMESTAMPTZ;
ALTER TABLE users ADD COLUMN IF NOT EXISTS bank_reject_reason TEXT;
ALTER TABLE users DROP CONSTRAINT IF EXISTS ck_users_bank_status;
ALTER TABLE users ADD CONSTRAINT ck_users_bank_status CHECK (bank_status IS NULL OR bank_status IN ('PENDING_VERIFICATION', 'VERIFIED', 'REJECTED'));

-- Lệnh chuyển tiền tự động gắn trên chính yêu cầu hoàn gói (một yêu cầu tối đa một lệnh; thử lại sau lỗi rõ ràng dùng khóa code-N).
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_code VARCHAR(40);
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_provider VARCHAR(20);
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_provider_ref VARCHAR(100);
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_status VARCHAR(20);
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_attempt INT NOT NULL DEFAULT 1;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_last_attempt_at TIMESTAMPTZ;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_fail_reason TEXT;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_gateway_status VARCHAR(40);
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_bank_snapshot JSONB;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_requested_by UUID REFERENCES users(id) ON DELETE RESTRICT;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_requested_at TIMESTAMPTZ;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_paid_at TIMESTAMPTZ;
ALTER TABLE depot_subscription_refunds ADD COLUMN IF NOT EXISTS payout_version INT NOT NULL DEFAULT 0;
ALTER TABLE depot_subscription_refunds DROP CONSTRAINT IF EXISTS ck_subscription_refund_payout;
-- PENDING/PROCESSING/FAILED/UNKNOWN chỉ khi yêu cầu còn APPROVED; PAID (tự động) và MANUAL (Admin chuyển tay thay lệnh) đi cùng REFUNDED.
ALTER TABLE depot_subscription_refunds ADD CONSTRAINT ck_subscription_refund_payout CHECK (
  (payout_status IS NULL AND payout_code IS NULL)
  OR (payout_status IN ('PENDING', 'PROCESSING', 'FAILED', 'UNKNOWN') AND status = 'APPROVED' AND payout_code IS NOT NULL AND payout_provider IS NOT NULL)
  OR (payout_status IN ('PAID', 'MANUAL') AND status = 'REFUNDED' AND payout_code IS NOT NULL));
ALTER TABLE depot_subscription_refunds DROP CONSTRAINT IF EXISTS ck_subscription_refund_payout_provider;
ALTER TABLE depot_subscription_refunds ADD CONSTRAINT ck_subscription_refund_payout_provider CHECK (payout_provider IS NULL OR payout_provider IN ('SIMULATED', 'PAYOS'));
ALTER TABLE depot_subscription_refunds DROP CONSTRAINT IF EXISTS ck_subscription_refund_payout_attempt;
ALTER TABLE depot_subscription_refunds ADD CONSTRAINT ck_subscription_refund_payout_attempt CHECK (payout_attempt >= 1 AND payout_version >= 0);
CREATE UNIQUE INDEX IF NOT EXISTS ux_subscription_refund_payout_code ON depot_subscription_refunds(payout_code) WHERE payout_code IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_subscription_refund_payout_ref ON depot_subscription_refunds(payout_provider_ref) WHERE payout_provider_ref IS NOT NULL AND payout_provider_ref <> '';
CREATE INDEX IF NOT EXISTS ix_subscription_refund_payout_due ON depot_subscription_refunds(payout_last_attempt_at, id) WHERE payout_status IN ('PROCESSING', 'UNKNOWN');

-- Cấu hình mặc định (không ghi đè giá trị Admin đã đặt): mô phỏng, tắt chuyển thử.
INSERT INTO system_configs (config_key, config_value, description) VALUES
    ('payout.provider', 'SIMULATED', 'Nhà cung cấp chi hộ hoàn tiền gói: SIMULATED hoặc PAYOS'),
    ('payout.test_enabled', 'false', 'Cho phép Admin chuyển thử số nhỏ qua kênh chi'),
    ('payout.test_max_amount', '10000', 'Số tiền tối đa mỗi lần chuyển thử (VND)')
ON CONFLICT (config_key) DO NOTHING;
-- RETRACK_SUBSCRIPTION_AUTO_REFUND_V1_END

-- Tài khoản nhận tiền hàng được chốt riêng theo lô, không thay hồ sơ hoàn tiền gói.
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS payment_account_json JSONB;

-- RETRACK_DEPOT_COST_AMOUNT_V2_BEGIN
-- Nâng DB cũ trước khi chạy backend mới. Không backfill/sửa snapshot tiền của giao dịch cũ.
ALTER TABLE depot_batch_cost_sources ADD COLUMN IF NOT EXISTS cost_amount NUMERIC(18,0) CHECK (cost_amount >= 0);
ALTER TABLE depot_reuse_sales ADD COLUMN IF NOT EXISTS cost_amount NUMERIC(18,0) CHECK (cost_amount >= 0);
ALTER TABLE depot_cost_reconciliations ADD COLUMN IF NOT EXISTS cost_amount NUMERIC(18,0) CHECK (cost_amount >= 0);
-- RETRACK_DEPOT_COST_AMOUNT_V2_END
-- RETRACK_FACTORY_DEMAND_DEADLINE_V1_BEGIN
-- Sửa đúng dấu thời gian do form Factory cũ gửi: cuối ngày UTC -> cuối ngày Việt Nam.
-- Không đổi ngày Factory đã chọn, tiền, trạng thái hay updated_at. Chạy lại không dịch tiếp.
UPDATE factory_demands SET deadline = deadline - INTERVAL '7 hours'
WHERE (deadline AT TIME ZONE 'UTC')::time = TIME '23:59:59';
-- RETRACK_FACTORY_DEMAND_DEADLINE_V1_END
-- Refresh token của phiên web (cookie HttpOnly). Chỉ lưu mã băm SHA-256.
CREATE TABLE IF NOT EXISTS refresh_tokens (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    token_hash VARCHAR(64) NOT NULL,
    family_id UUID NOT NULL,
    created_at TIMESTAMPTZ NOT NULL,
    expires_at TIMESTAMPTZ NOT NULL,
    revoked_at TIMESTAMPTZ
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_refresh_tokens_hash ON refresh_tokens(token_hash);
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user ON refresh_tokens(user_id);
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_family ON refresh_tokens(family_id);

-- RETRACK_SCHEMA_END

-- RETRACK_SEED_BEGIN
-- RETRACK_ACCOUNT_EMAIL_SEED_BEGIN
-- Đổi email hai Owner và Seller seed đã có; giữ UUID, mật khẩu, ngân hàng và liên kết kho/giao dịch.
-- DB đang dùng: backup, chạy riêng khối này trong transaction với SET LOCAL retrack.seed_demo='on'.
DO $depot_seed_emails$
DECLARE item RECORD; previous TEXT; seed_role TEXT;
BEGIN
    IF current_setting('retrack.seed_demo',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
    PERFORM id FROM users WHERE id IN ('00000000-0000-0000-0000-000000000003','fb000000-0000-4000-8000-000000000001',
        '063ea15d-151f-5cac-9c09-58555d7e31f9','00000000-0000-0000-0000-000000000002')
        OR lower(email) IN ('giango9981@gmail.com','giansde180117@fpt.edu.vn','nguyenlanviet224@gmail.com') ORDER BY id FOR UPDATE;
    FOR item IN SELECT * FROM (VALUES
        ('00000000-0000-0000-0000-000000000003'::uuid,'depot@retrack.vn','giango9981@gmail.com','DEPOT_OWNER'),
        ('fb000000-0000-4000-8000-000000000001'::uuid,'depot2@retrack.vn','giansde180117@fpt.edu.vn','DEPOT_OWNER'),
        ('00000000-0000-0000-0000-000000000002'::uuid,'seller@retrack.vn','nguyenlanviet224@gmail.com','SELLER')
    ) v(id,old_email,new_email,expected_role) LOOP
        -- Bộ seed cũ dùng UUID khác cho Depot 2; giữ ID cũ để không đứt liên kết kho/nhân viên.
        IF item.id='fb000000-0000-4000-8000-000000000001' AND NOT EXISTS(SELECT 1 FROM users WHERE id=item.id)
            AND EXISTS(SELECT 1 FROM users WHERE id='063ea15d-151f-5cac-9c09-58555d7e31f9') THEN
            item.id := '063ea15d-151f-5cac-9c09-58555d7e31f9'::uuid;
        END IF;
        IF EXISTS(SELECT 1 FROM users WHERE lower(email)=item.new_email AND id<>item.id) THEN
            RAISE EXCEPTION 'Email mới của tài khoản seed % đã thuộc người khác; không gộp hoặc ghi đè.',item.id;
        END IF;
        SELECT email,role INTO previous,seed_role FROM users WHERE id=item.id;
        IF NOT FOUND THEN CONTINUE; END IF;
        IF seed_role<>item.expected_role OR lower(previous) NOT IN (item.old_email,item.new_email) THEN
            RAISE EXCEPTION 'Tài khoản seed % không khớp email/role dự kiến; không đổi tài khoản khác.',item.id;
        END IF;
        IF previous=item.new_email THEN CONTINUE; END IF;
        UPDATE users SET email=item.new_email WHERE id=item.id;
        INSERT INTO audit_logs(user_id,action,entity_name,entity_id,old_data,new_data,created_at)
        VALUES(item.id,'SEED_ACCOUNT_EMAIL','users',item.id,jsonb_build_object('Email',previous)::text,
            jsonb_build_object('Email',item.new_email,'Source','SEED_ACCOUNT_EMAIL_V1')::text,NOW());
    END LOOP;
END $depot_seed_emails$;
-- RETRACK_ACCOUNT_EMAIL_SEED_END

-- RETRACK_SEED_LABELS_BEGIN
-- Chỉ đổi nội dung hiển thị của UUID seed có nhãn cũ khớp chính xác.
-- Không đổi tài khoản, ảnh minh chứng, tham chiếu thanh toán, tiền, lượng hoặc trạng thái.
DO $seed_labels$
DECLARE target RECORD; trigger_name TEXT; trigger_names TEXT[]; labels JSONB := '{
  "Nhu cầu demo PET.": "Thu mua chai PET đã phân loại, sạch và khô; ưu tiên hàng đóng kiện.",
  "Nhu cầu demo nhôm.": "Thu mua nhôm phế liệu đã phân loại, không lẫn sắt và nhựa.",
  "Nhu cầu demo bìa carton.": "Thu mua bìa carton khô, đã ép kiện; không nhận hàng ẩm mốc.",
  "Nhu cầu demo nhựa HDPE.": "Thu mua can và chai HDPE đã làm sạch, phân riêng theo màu.",
  "Nhu cầu demo đồng.": "Thu mua đồng dây và đồng phế liệu đã tách vỏ, hạn chế tạp chất.",
  "Nhu cầu demo giấy.": "Thu mua giấy văn phòng, giấy báo đã phân loại và giữ khô.",
  "Yêu cầu mới để thử Seller → Employee.": "Thu gom chai nhựa và giấy đã phân loại tại nhà, vui lòng gọi trước khi đến.",
  "Yêu cầu đã nhận để thử hồ sơ Employee.": "Thu gom bao chai PET và giấy cũ, hàng để sẵn trước cửa nhà.",
  "Yêu cầu hoàn tất để tạo tồn kho PET mẫu; không phải giao dịch thật.": "Chai PET đã phân loại và đóng bao, đã cân và bàn giao đủ.",
  "Hoàn tất thu gom bìa carton để tạo tồn kho mẫu.": "Bìa carton khô đã được thu gom, cân và bàn giao cho kho.",
  "Hoàn tất thu gom nhôm để tạo tồn kho mẫu.": "Nhôm phế liệu đã phân loại, hoàn tất cân và bàn giao cho kho.",
  "Yêu cầu đã nhận để kiểm tra lịch Employee.": "Thu gom phế liệu theo lịch đã hẹn, vui lòng liên hệ trước khi đến.",
  "Yêu cầu mới để kiểm tra danh sách có phân trang.": "Thu gom đồ gia dụng hỏng và phế liệu tại nhà, đã gom riêng từng loại.",
  "Bìa carton sạch, lô công khai để thử lọc vật liệu và nhu cầu Factory.": "Bìa carton khô, sạch, đã bó gọn và sẵn sàng giao nhà máy.",
  "Nhôm phân loại, lô công khai để thử Factory nhận mua.": "Nhôm phế liệu đã phân loại, không lẫn sắt, sẵn sàng bàn giao.",
  "Chuyến xe demo sẵn sàng": "Có lô hàng chờ vận chuyển",
  "Lô LO-DEMO-AL-02 tại điểm thu gom Hải Châu đang chờ tài xế nhận.": "Lô LX-NHOM-0002 tại điểm thu gom Hải Châu đang chờ tài xế nhận.",
  "Chuyến vận chuyển demo mới": "Có chuyến giao hàng mới",
  "Chuyến demo tại chỗ Đà Nẵng": "Lịch giao hàng tại Ngũ Hành Sơn",
  "[DEMO-DRIVER-LOCAL] Nhà máy test Đà Nẵng": "Nguyễn Thanh Hải",
  "[DEMO-DRIVER-LOCAL] Kho test tại chỗ Đà Nẵng": "Kho Thu Mua Hòa Hải",
  "[DEMO-DRIVER-LOCAL] Nhà máy test tại chỗ Đà Nẵng": "Nhà máy Tái chế Hòa Hải",
  "Nguồn PET thử vận chuyển, chưa khai vốn": "Chai PET chờ giao - nguồn nhập bổ sung",
  "[DEMO-DRIVER-LOCAL] Nguồn PET tại chỗ, chưa khai vốn": "Chai PET tại khu tiếp nhận Ngũ Hành Sơn",
  "Đơn demo đã cân, bàn giao và nhận đủ tiền; dùng đối chiếu đánh giá kho.": "Đã thu gom, cân, bàn giao và thanh toán đầy đủ theo thỏa thuận.",
  "Khu vực đường Châu Thị Vĩnh Tế, Đà Nẵng (địa chỉ demo)": "Khu vực đường Châu Thị Vĩnh Tế, Ngũ Hành Sơn, Đà Nẵng",
  "Nguồn demo FIFO; vốn nhập đã gồm chi phí trực tiếp. Không phải giá thu mua công bố.": "Chai PET đã phân loại, đóng bao; giá vốn gồm tiền mua và chi phí trực tiếp đã ghi.",
  "LO-DEMO-FACTORY-01": "LX-PET-0001",
  "LO-DEMO-CARD-01": "LX-CARTON-0001",
  "LO-DEMO-AL-01": "LX-NHOM-0001",
  "LO-DEMO-AL-02": "LX-NHOM-0002",
  "LO-DEMO-CARD-02": "LX-CARTON-0002",
  "LO-DEMO-PET-QC": "LX-PET-0002",
  "LO-DEMO-AL-KCS": "LX-NHOM-0003",
  "LO-DEMO-CARD-VER": "LX-CARTON-0003",
  "LO-DEMO-PET-PAID": "LX-PET-0003",
  "LO-DEMO-AL-REJ": "LX-NHOM-0004",
  "DRV-DEMO-01": "VC-PET-01",
  "DRV-DN-LOCAL-01": "VC-NHS-01",
  "Lô DRV-DEMO-01 đang chờ nhận. Chỉ dùng kiểm thử.": "Lô VC-PET-01 đã sẵn sàng, vui lòng xác nhận lịch nhận hàng.",
  "DRV-DN-LOCAL-01: thử nhận chuyến, camera/GPS lấy hàng, khởi hành và giao hàng tại chỗ.": "VC-NHS-01: hàng đã đóng bao, vui lòng xác nhận nhận chuyến và thời gian giao.",
  "DRV-DEMO-02": "VC-PET-02",
  "DRV-DN-LOCAL-02": "VC-NHS-02",
  "Lô DRV-DEMO-02 đang chờ nhận. Chỉ dùng kiểm thử.": "Lô VC-PET-02 đã sẵn sàng, vui lòng xác nhận lịch nhận hàng.",
  "DRV-DN-LOCAL-02: thử nhận chuyến, camera/GPS lấy hàng, khởi hành và giao hàng tại chỗ.": "VC-NHS-02: hàng đã đóng bao, vui lòng xác nhận nhận chuyến và thời gian giao.",
  "DRV-DEMO-03": "VC-PET-03",
  "DRV-DN-LOCAL-03": "VC-NHS-03",
  "Lô DRV-DEMO-03 đang chờ nhận. Chỉ dùng kiểm thử.": "Lô VC-PET-03 đã sẵn sàng, vui lòng xác nhận lịch nhận hàng.",
  "DRV-DN-LOCAL-03: thử nhận chuyến, camera/GPS lấy hàng, khởi hành và giao hàng tại chỗ.": "VC-NHS-03: hàng đã đóng bao, vui lòng xác nhận nhận chuyến và thời gian giao.",
  "[DEMO FIFO PET V1] Đợt 01": "Nhập chai PET - Đợt 01",
  "[DEMO FIFO PET V1] Đợt 02": "Nhập chai PET - Đợt 02",
  "[DEMO FIFO PET V1] Đợt 03": "Nhập chai PET - Đợt 03",
  "[DEMO FIFO PET V1] Đợt 04": "Nhập chai PET - Đợt 04",
  "[DEMO FIFO PET V1] Đợt 05": "Nhập chai PET - Đợt 05",
  "[DEMO FIFO PET V1] Đợt 06": "Nhập chai PET - Đợt 06",
  "[DEMO FIFO PET V1] Đợt 07": "Nhập chai PET - Đợt 07",
  "Khu vực X7P4+XF9, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)": "Khu vực X7P4+XF9, phường Ngũ Hành Sơn, Đà Nẵng",
  "Khu đô thị FPT, phường Ngũ Hành Sơn, Đà Nẵng (địa điểm demo)": "Khu đô thị FPT, phường Ngũ Hành Sơn, Đà Nẵng"
}'::JSONB;
BEGIN
    IF current_setting('retrack.seed_demo',true)='off' THEN RETURN; END IF;
    FOR target IN SELECT * FROM (VALUES
        ('factory_demands','note',ARRAY['00000000-0000-0000-0000-000000000040','00000000-0000-0000-0000-000000000041','00000000-0000-0000-0000-000000000042','00000000-0000-0000-0000-000000000043','00000000-0000-0000-0000-000000000044','00000000-0000-0000-0000-000000000045']::UUID[]),
        ('pickup_requests','description',ARRAY['00000000-0000-0000-0000-000000001001','00000000-0000-0000-0000-000000001002','00000000-0000-0000-0000-000000001003','00000000-0000-0000-0000-000000001004','00000000-0000-0000-0000-000000001005','00000000-0000-0000-0000-000000001006','00000000-0000-0000-0000-000000001007','00000000-0000-0000-0000-000000001008','00000000-0000-0000-0000-000000001009','00000000-0000-0000-0000-000000001021','00000000-0000-0000-0000-000000001022','00000000-0000-0000-0000-000000001023','00000000-0000-0000-0000-000000001024','00000000-0000-0000-0000-000000001025','00000000-0000-0000-0000-000000001026','00000000-0000-0000-0000-000000001027','fd100000-0000-4000-8000-000000000031','fd100000-0000-4000-8000-000000000032','fd100000-0000-4000-8000-000000000041','fd100000-0000-4000-8000-000000000042']::UUID[]),
        ('inventory_batches','code',ARRAY['00000000-0000-0000-0000-000000001101','00000000-0000-0000-0000-000000001102','00000000-0000-0000-0000-000000001103','00000000-0000-0000-0000-000000001104','00000000-0000-0000-0000-000000001105','00000000-0000-0000-0000-000000001111','00000000-0000-0000-0000-000000001112','00000000-0000-0000-0000-000000001113','00000000-0000-0000-0000-000000001114','00000000-0000-0000-0000-000000001115','d6100000-0000-4000-8000-000000000001','d6100000-0000-4000-8000-000000000002','d6100000-0000-4000-8000-000000000003','d8500000-0000-4000-8000-000000000001','d8500000-0000-4000-8000-000000000002','d8500000-0000-4000-8000-000000000003']::UUID[]),
        ('inventory_batches','description',ARRAY['00000000-0000-0000-0000-000000001101','00000000-0000-0000-0000-000000001102','00000000-0000-0000-0000-000000001103','00000000-0000-0000-0000-000000001104','00000000-0000-0000-0000-000000001105','00000000-0000-0000-0000-000000001111','00000000-0000-0000-0000-000000001112','00000000-0000-0000-0000-000000001113','00000000-0000-0000-0000-000000001114','00000000-0000-0000-0000-000000001115','d6100000-0000-4000-8000-000000000001','d6100000-0000-4000-8000-000000000002','d6100000-0000-4000-8000-000000000003','d8500000-0000-4000-8000-000000000001','d8500000-0000-4000-8000-000000000002','d8500000-0000-4000-8000-000000000003']::UUID[]),
        ('users','full_name',ARRAY['d8300000-0000-4000-8000-000000000001']::UUID[]),
        ('depots','address',ARRAY['00000000-0000-0000-0000-000000000010']::UUID[]),
        ('factories','address',ARRAY['00000000-0000-0000-0000-000000000020']::UUID[]),
        ('depots','name',ARRAY['00000000-0000-0000-0000-000000000010']::UUID[]),
        ('factories','name',ARRAY['d8200000-0000-4000-8000-000000000001']::UUID[]),
        ('depot_stock_receipts','reference',ARRAY['d8800000-0000-4000-8000-000000000001','d8800000-0000-4000-8000-000000000002','259cbb14-921b-895d-74bc-b5595c4ecb0e','f357c841-61c4-1346-bbc6-8764ff467b41','49092ef9-f5fa-ba23-08b4-9bb8e54997c1','2ccfcc54-b862-6f89-3f32-b34755a8d77a','04ffbd3f-e5a8-a4e2-d46e-4fb4b846b49a','d2a1104a-d22c-8b6d-46c6-cdd691f05743','1eabfb40-f045-3b58-18b4-6cda3c1dc4ea','9dbc64db-d210-01ba-9b1a-e4b53c8cbfbd','0bec43ba-6594-2302-b1bb-720b360767ae','5b04ff4f-928e-d759-cd89-70bae6e63ee6','bd93de10-bd16-d9d6-832e-dc62bb14ed75','ac4f891a-a080-0fe9-4a26-d4f98089bddb','e2755a1d-f568-63aa-6be1-fd34e8fca074','61eb0a79-83ba-aaa6-eed1-a1d8b92a3c16','4db7b274-8385-04b9-967b-cf652465c1dd','23d0399c-5aba-f37d-aa66-4409a0dc5064','eb4c8f07-645f-377b-436e-bcf9f195c475','974ca161-4171-1718-ff11-5438b5245a2a','2aae48de-ffb2-0a02-133c-d253b1683707','f70dc919-bced-2d25-f932-d71016347dee','24e68224-2626-f85c-f7db-86b2aadd78f0','67959c11-8286-448c-72b1-82aeaadb84ed','08934c64-c58f-c882-170f-0d26a82c077c','63b3fa73-a982-c9f4-3fc5-5e5f99b4e818','d342eb65-bdbe-b329-c3fb-b2f9f4d7ce7f','66cc0ce1-ac0e-842c-36f5-f7137e8909a2','a4485225-6716-866f-9357-dcba1e3901dd','691b1452-b18d-13d5-edf4-f643d18c0edf']::UUID[]),
        ('depot_stock_lines','condition_note',ARRAY['8b523265-7d50-5489-722e-fb5a2791e0b6','4274486f-b9c0-e083-1276-c3e77c248576','2ea953d4-819b-37c5-afe0-5fbc8c20d3c5','687e58a6-e987-0661-38d4-df1d969a4c21','a3f5a4af-ce30-f244-558c-2e7d8d71839b','f7a1a5d5-0f31-1a1f-2710-53ed65124925','8401f3e7-b0c8-66c4-89c4-e42e2759c5be','595c51aa-b036-0da2-84f7-c1d281c136bc','db400983-d69c-bcd5-7581-45ffa2c536bb','e07f7e25-9157-e801-a049-fdf7b6be10bf','c4b2763c-71f7-e5dd-8992-8e7825fe4903','85fcb9d7-8531-f286-a866-5add68193914','b69627d3-0380-435b-0292-ed95ddfebae7','7021ffdd-2411-366c-9785-f8fa9047a3b3','a37b7ad7-5e7c-3f48-6701-b045674ae94a','8b7cc778-22a2-58fe-52d2-584d5e449369','b9cb3ff6-fda7-1402-873a-32f980d24426','e03cd95b-f458-3c16-2b48-a25bd469dd5a','183a3dca-dfc5-88bf-9395-de5bb834aa4b','f2f3e047-4d63-b405-1b0e-62341cd11c94','a3d4e52e-c4d5-95fe-384c-f5e62525122d','ba6c17f7-229d-b5f2-7a8d-23d687d25ca6','b921f630-37c1-957b-ab3e-b5dda445ca68','1ae52833-0f9e-1d56-0285-6161f9d4b565','894d67bd-3cd3-68f2-e22a-11d765b7d771','3ba60c72-165e-c4be-07a5-5ec0c0ddec0c','d57b25bb-1e0c-b8eb-f317-12dc7817c3d3','728602a5-6c26-20da-8a43-736903f6932d']::UUID[]),
        ('liquidation_lots','address',ARRAY['00000000-0000-0000-0000-000000001801','00000000-0000-0000-0000-000000001802']::UUID[]),
        ('notifications','title',ARRAY['00000000-0000-0000-0000-000000001301','d6500000-0000-4000-8000-000000000001','d6500000-0000-4000-8000-000000000002','d6500000-0000-4000-8000-000000000003','d8700000-0000-4000-8000-000000000001','d8700000-0000-4000-8000-000000000002','d8700000-0000-4000-8000-000000000003']::UUID[]),
        ('notifications','message',ARRAY['00000000-0000-0000-0000-000000001301','d6500000-0000-4000-8000-000000000001','d6500000-0000-4000-8000-000000000002','d6500000-0000-4000-8000-000000000003','d8700000-0000-4000-8000-000000000001','d8700000-0000-4000-8000-000000000002','d8700000-0000-4000-8000-000000000003']::UUID[])
    ) s(table_name,column_name,ids) LOOP
        -- Đổi nhãn không được làm updated_at đổi mốc FIFO/thời điểm báo cáo.
        SELECT coalesce(array_agg(t.tgname::text),ARRAY[]::TEXT[]) INTO trigger_names
        FROM pg_trigger t JOIN pg_proc p ON p.oid=t.tgfoid
        WHERE t.tgrelid=to_regclass(target.table_name) AND NOT t.tgisinternal
            AND t.tgenabled='O' AND p.proname='set_updated_at';
        FOREACH trigger_name IN ARRAY trigger_names LOOP
            EXECUTE format('ALTER TABLE %I DISABLE TRIGGER %I',target.table_name,trigger_name);
        END LOOP;
        EXECUTE format('UPDATE %I t SET %I=m.value FROM jsonb_each_text($1) m WHERE t.id=ANY($2) AND t.%I=m.key',
            target.table_name,target.column_name,target.column_name) USING labels,target.ids;
        FOREACH trigger_name IN ARRAY trigger_names LOOP
            EXECUTE format('ALTER TABLE %I ENABLE TRIGGER %I',target.table_name,trigger_name);
        END LOOP;
    END LOOP;
    UPDATE depot_batch_cost_sources s SET source_label=m.value FROM jsonb_each_text(labels) m
    WHERE s.source_type='RECEIPT' AND s.source_id=ANY(ARRAY['8b523265-7d50-5489-722e-fb5a2791e0b6','4274486f-b9c0-e083-1276-c3e77c248576','2ea953d4-819b-37c5-afe0-5fbc8c20d3c5','687e58a6-e987-0661-38d4-df1d969a4c21','a3f5a4af-ce30-f244-558c-2e7d8d71839b','f7a1a5d5-0f31-1a1f-2710-53ed65124925','8401f3e7-b0c8-66c4-89c4-e42e2759c5be','595c51aa-b036-0da2-84f7-c1d281c136bc','db400983-d69c-bcd5-7581-45ffa2c536bb','e07f7e25-9157-e801-a049-fdf7b6be10bf','c4b2763c-71f7-e5dd-8992-8e7825fe4903','85fcb9d7-8531-f286-a866-5add68193914','b69627d3-0380-435b-0292-ed95ddfebae7','7021ffdd-2411-366c-9785-f8fa9047a3b3','a37b7ad7-5e7c-3f48-6701-b045674ae94a','8b7cc778-22a2-58fe-52d2-584d5e449369','b9cb3ff6-fda7-1402-873a-32f980d24426','e03cd95b-f458-3c16-2b48-a25bd469dd5a','183a3dca-dfc5-88bf-9395-de5bb834aa4b','f2f3e047-4d63-b405-1b0e-62341cd11c94','a3d4e52e-c4d5-95fe-384c-f5e62525122d','ba6c17f7-229d-b5f2-7a8d-23d687d25ca6','b921f630-37c1-957b-ab3e-b5dda445ca68','1ae52833-0f9e-1d56-0285-6161f9d4b565','894d67bd-3cd3-68f2-e22a-11d765b7d771','3ba60c72-165e-c4be-07a5-5ec0c0ddec0c','d57b25bb-1e0c-b8eb-f317-12dc7817c3d3','728602a5-6c26-20da-8a43-736903f6932d']::UUID[]) AND s.source_label=m.key;
END $seed_labels$;
-- RETRACK_SEED_LABELS_END

-- Dữ liệu mẫu nằm cùng file để thành viên chỉ cần chạy một lần.
DO $retrack_seed$
BEGIN
IF current_setting('retrack.seed_demo', true) = 'on' THEN
-- Hai bản ghi giữ FK của lịch sử/cân/thanh toán chung; không còn là tài khoản test đăng nhập.
UPDATE users SET email='employee.dispatch01@retrack.test', is_active=FALSE
WHERE id='00000000-0000-0000-0000-000000000004' AND email='employee@retrack.vn' AND role='DEPOT_EMPLOYEE';
UPDATE users SET email='employee.dispatch06@retrack.test', is_active=FALSE
WHERE id='00000000-0000-0000-0000-00000000000c' AND email='employee2@retrack.vn' AND role='DEPOT_EMPLOYEE';

-- Dữ liệu demo dùng cục bộ/phát triển, không dùng production.
-- Schema đã được dựng ở phần trên; seed chạy trong cùng transaction khi tùy chọn đang bật.
-- Có thể chạy lại; các UUID fixture đã có sẽ được giữ nguyên.
-- Tài khoản demo được tạo khi email/ID chưa tồn tại; mật khẩu chỉ lưu dạng BCrypt.
-- Không dùng thông tin demo cho môi trường thật.



-- Tài khoản đăng nhập cho Admin, bốn Seller, Depot Owner, hai Employee, hai Driver và ba Factory.
INSERT INTO users (id, email, password_hash, role, full_name, phone, is_active, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000000001', 'admin@retrack.vn',    '$2a$11$eNEiPwGZnOqVlHiSydDe4exEtVDa5h2t8vR.VBK/tTAv/W1mHBOwW', 'ADMIN',          'Quản trị viên ReTrack', '0900000001', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000002', 'nguyenlanviet224@gmail.com',   '$2a$11$J/edu1SVelH8SrExp6JGNuuWmaRMULzpLjFhA.1/WcMzB2.O8Hsom', 'SELLER',         'Nguyễn Thị Lan',        '0911111111', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000003', 'giango9981@gmail.com',    '$2a$11$i0GJ0.h60xsCKWZ8XvYkJ.guY1aYe9ykxcsg22/KvM4PZ7kXr6Sce', 'DEPOT_OWNER',    'Ngô Sỹ Giá',             '0922222222', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000004', 'employee.dispatch01@retrack.test', '$2a$11$7cergszHVwtBQKDOOIM.POdnPLveC9s7edhE2hY6/rStLyg.889hm', 'DEPOT_EMPLOYEE', 'Lê Hoàng Phúc',           '0933333333', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000005', 'driver@retrack.vn',   '$2a$11$d7vd3QQIgwwE8U/3VvpwGuThZU0vhoxsA2jrzvkQ5qkL3KiWgx3UG', 'DRIVER',         'Phạm Văn Hùng',          '0944444444', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000006', 'factory@retrack.vn',  '$2a$11$mIHozvQGf7pIuXnWk4j03OKdxo7q27HVkx3LzqUu3cm2rrhjNCzmG', 'FACTORY',        'Eco Plastics Vietnam',   '0955555551', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000007', 'factory2@retrack.vn', '$2a$11$mIHozvQGf7pIuXnWk4j03OKdxo7q27HVkx3LzqUu3cm2rrhjNCzmG', 'FACTORY',        'Công Ty Kim Loại Phú Lợi','0955555552', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000008', 'factory3@retrack.vn', '$2a$11$mIHozvQGf7pIuXnWk4j03OKdxo7q27HVkx3LzqUu3cm2rrhjNCzmG', 'FACTORY',        'Nhà Máy Giấy Miền Trung','0955555553', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000009', 'seller2@retrack.vn',  '$2a$11$J/edu1SVelH8SrExp6JGNuuWmaRMULzpLjFhA.1/WcMzB2.O8Hsom', 'SELLER',         'Trần Thị Hương',        '0911111112', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-00000000000a', 'seller3@retrack.vn',  '$2a$11$J/edu1SVelH8SrExp6JGNuuWmaRMULzpLjFhA.1/WcMzB2.O8Hsom', 'SELLER',         'Phạm Minh Khoa',        '0911111113', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-00000000000b', 'seller4@retrack.vn',  '$2a$11$J/edu1SVelH8SrExp6JGNuuWmaRMULzpLjFhA.1/WcMzB2.O8Hsom', 'SELLER',         'Lê Thanh Mai',          '0911111114', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-00000000000c', 'employee.dispatch06@retrack.test','$2a$11$7cergszHVwtBQKDOOIM.POdnPLveC9s7edhE2hY6/rStLyg.889hm', 'DEPOT_EMPLOYEE', 'Nguyễn Anh Khoa',       '0933333334', TRUE, NOW(), NOW()),
    ('00000000-0000-0000-0000-00000000000d', 'driver2@retrack.vn',  '$2a$11$d7vd3QQIgwwE8U/3VvpwGuThZU0vhoxsA2jrzvkQ5qkL3KiWgx3UG', 'DRIVER',         'Trần Văn Hải',          '0944444445', TRUE, NOW(), NOW())
ON CONFLICT DO NOTHING;

-- Chặn việc âm thầm nối dữ liệu demo vào tài khoản cùng email nhưng sai ID/role.
DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM (VALUES
            ('00000000-0000-0000-0000-000000000001'::uuid, 'admin@retrack.vn', 'ADMIN'),
            ('00000000-0000-0000-0000-000000000002'::uuid, 'nguyenlanviet224@gmail.com', 'SELLER'),
            ('00000000-0000-0000-0000-000000000003'::uuid, 'giango9981@gmail.com', 'DEPOT_OWNER'),
            ('00000000-0000-0000-0000-000000000004'::uuid, 'employee.dispatch01@retrack.test', 'DEPOT_EMPLOYEE'),
            ('00000000-0000-0000-0000-000000000005'::uuid, 'driver@retrack.vn', 'DRIVER'),
            ('00000000-0000-0000-0000-000000000006'::uuid, 'factory@retrack.vn', 'FACTORY'),
            ('00000000-0000-0000-0000-000000000007'::uuid, 'factory2@retrack.vn', 'FACTORY'),
            ('00000000-0000-0000-0000-000000000008'::uuid, 'factory3@retrack.vn', 'FACTORY'),
            ('00000000-0000-0000-0000-000000000009'::uuid, 'seller2@retrack.vn', 'SELLER'),
            ('00000000-0000-0000-0000-00000000000a'::uuid, 'seller3@retrack.vn', 'SELLER'),
            ('00000000-0000-0000-0000-00000000000b'::uuid, 'seller4@retrack.vn', 'SELLER'),
            ('00000000-0000-0000-0000-00000000000c'::uuid, 'employee.dispatch06@retrack.test', 'DEPOT_EMPLOYEE'),
            ('00000000-0000-0000-0000-00000000000d'::uuid, 'driver2@retrack.vn', 'DRIVER')
        ) AS expected(id, email, role)
        LEFT JOIN users u ON u.id = expected.id AND u.email = expected.email AND u.role = expected.role
        WHERE u.id IS NULL
    ) THEN
        RAISE EXCEPTION 'Một tài khoản demo đã tồn tại với ID/email/role khác. Không tiếp tục seed để tránh nối nhầm dữ liệu.';
    END IF;
END
$$;

INSERT INTO depots (id, owner_id, name, address, latitude, longitude, rating, contact_phone, description, created_at)
VALUES ('00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000003',
        'Kho Thu Mua An Phú', '120 Cách Mạng Tháng 8, phường Khuê Trung, quận Cẩm Lệ, Đà Nẵng',
        16.0265000, 108.2115000, 0, '0922222222', 'Thu mua giấy, nhựa và kim loại đã phân loại tại Đà Nẵng.', NOW())
ON CONFLICT DO NOTHING;

INSERT INTO depots (id, owner_id, name, address, latitude, longitude, rating, contact_phone, description, created_at)
VALUES
    ('00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000003',
     'Điểm thu gom Hải Châu', 'Khu vực Chợ Hàn, 119 Trần Phú, Hải Châu, Đà Nẵng',
     16.0683600, 108.2244300, 0, '0922222222', 'Điểm thu mua và tập kết hàng khu vực trung tâm Đà Nẵng.', NOW()),
    ('00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000003',
     'Kho thu gom Cẩm Lệ', 'Khu vực Cẩm Lệ, Đà Nẵng',
     16.0150000, 108.2100000, 0, '0922222222', 'Kho thu gom phế liệu khu vực phía nam trung tâm Đà Nẵng.', NOW())
ON CONFLICT DO NOTHING;

-- Chỉ ba kho demo được đánh dấu đã duyệt; kho thật cần Admin đối soát hồ sơ.
UPDATE depots SET verification_status = 'APPROVED'
WHERE id IN ('00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000011')
  AND owner_id IN ('00000000-0000-0000-0000-000000000003','fb000000-0000-4000-8000-000000000001');

INSERT INTO depot_staffs (id, depot_id, user_id, staff_type, is_active)
VALUES
    ('00000000-0000-0000-0000-000000000031', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000005', 'DRIVER', TRUE),
    ('00000000-0000-0000-0000-000000000033', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000005', 'DRIVER', TRUE),
    ('00000000-0000-0000-0000-000000000035', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000005', 'DRIVER', TRUE),
    ('00000000-0000-0000-0000-000000000037', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-00000000000d', 'DRIVER', TRUE)
ON CONFLICT DO NOTHING;

-- Mỗi nhà máy có mã vật liệu chuẩn đúng với MaterialCatalog của API.
INSERT INTO factories (id, owner_id, name, address, latitude, longitude, rating, contact_phone,
                       capacity_kg_per_month, minimum_purity_percent, accepted_materials, created_at, province_code, verification_status)
VALUES
    ('00000000-0000-0000-0000-000000000020', '00000000-0000-0000-0000-000000000006', 'Eco Plastics Vietnam',
     'Khu đô thị FPT, phường Ngũ Hành Sơn, Đà Nẵng', 15.9832468, 108.2520905, 0,
     '0955555551', 20000, 0, 'PET,HDPE', NOW(), 48, 'APPROVED'),
    ('00000000-0000-0000-0000-000000000021', '00000000-0000-0000-0000-000000000007', 'Công Ty Kim Loại Phú Lợi',
     'Khu vực Hòa Khánh, Đà Nẵng', 16.0670000, 108.1500000, 0,
     '0955555552', 20000, 0, 'ALUMINUM,IRON,STEEL,COPPER', NOW(), 48, 'APPROVED'),
    ('00000000-0000-0000-0000-000000000022', '00000000-0000-0000-0000-000000000008', 'Nhà Máy Giấy Miền Trung',
     'Khu vực Cẩm Lệ, Đà Nẵng', 16.0150000, 108.2100000, 0,
     '0955555553', 20000, 0, 'PAPER,CARDBOARD', NOW(), 48, 'APPROVED')
ON CONFLICT DO NOTHING;

INSERT INTO factory_demands (id, factory_id, material_type, required_weight_kg, min_price_per_kg,
                             max_price_per_kg, deadline, is_active, note, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000000040', '00000000-0000-0000-0000-000000000020', 'PET', 5000, 8000, 12000, NOW() + INTERVAL '30 days', TRUE, 'Thu mua chai PET đã phân loại, sạch và khô; ưu tiên hàng đóng kiện.', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000041', '00000000-0000-0000-0000-000000000021', 'ALUMINUM', 3000, 20000, 30000, NOW() + INTERVAL '30 days', TRUE, 'Thu mua nhôm phế liệu đã phân loại, không lẫn sắt và nhựa.', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000042', '00000000-0000-0000-0000-000000000022', 'CARDBOARD', 4000, 2000, 4000, NOW() + INTERVAL '30 days', TRUE, 'Thu mua bìa carton khô, đã ép kiện; không nhận hàng ẩm mốc.', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000043', '00000000-0000-0000-0000-000000000020', 'HDPE', 2500, 9000, 14000, NOW() + INTERVAL '14 days', TRUE, 'Thu mua can và chai HDPE đã làm sạch, phân riêng theo màu.', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000044', '00000000-0000-0000-0000-000000000021', 'COPPER', 1200, 58000, 70000, NOW() + INTERVAL '21 days', TRUE, 'Thu mua đồng dây và đồng phế liệu đã tách vỏ, hạn chế tạp chất.', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000045', '00000000-0000-0000-0000-000000000022', 'PAPER', 3200, 2500, 3800, NOW() + INTERVAL '10 days', TRUE, 'Thu mua giấy văn phòng, giấy báo đã phân loại và giữ khô.', NOW(), NOW())
ON CONFLICT DO NOTHING;

-- Nhiều trạng thái từ yêu cầu mới đến hoàn tất để các role thử toàn bộ danh sách và tồn kho.
INSERT INTO pickup_requests (id, seller_id, target_depot_id, accepted_collector_id, description, address,
    latitude, longitude, preferred_datetime, gross_amount, platform_fee_percentage, platform_fee_amount,
    net_amount, status, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000001001', '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000010', NULL,
     'Thu gom chai nhựa và giấy đã phân loại tại nhà, vui lòng gọi trước khi đến.', 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng', 15.9874125, 108.2562344,
     NOW() + INTERVAL '2 hours', 0, 5, 0, 0, 'PENDING', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001002', '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000004',
     'Thu gom bao chai PET và giấy cũ, hàng để sẵn trước cửa nhà.', 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng', 15.9874125, 108.2562344,
     NOW() + INTERVAL '4 hours', 0, 5, 0, 0, 'SCHEDULED', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001003', '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000004',
     'Chai PET đã phân loại và đóng bao, đã cân và bàn giao đủ.', 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng', 15.9874125, 108.2562344,
     NOW() - INTERVAL '1 day', 2000000, 5, 100000, 1900000, 'DONE', NOW() - INTERVAL '2 days', NOW() - INTERVAL '1 day'),
    ('00000000-0000-0000-0000-000000001004', '00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000004',
     'Yêu cầu chờ chủ kho thanh toán cho Seller.', 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng', 15.9874125, 108.2562344,
     NOW() - INTERVAL '2 hours', 500000, 5, 25000, 475000, 'AWAITING_PAYMENT', NOW() - INTERVAL '1 day', NOW()),
    ('00000000-0000-0000-0000-000000001005', '00000000-0000-0000-0000-000000000009', '00000000-0000-0000-0000-000000000011', NULL,
     'Yêu cầu Seller mới tại Hải Châu.', 'Chợ Hàn, 119 Trần Phú, Hải Châu, Đà Nẵng', 16.0683600, 108.2244300,
     NOW() + INTERVAL '1 day', 0, 5, 0, 0, 'PENDING', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001006', '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-000000000011', NULL,
     'Yêu cầu nhôm mới tại Cẩm Lệ.', 'Khu vực Cẩm Lệ, Đà Nẵng', 16.0150000, 108.2100000,
     NOW() + INTERVAL '3 hours', 0, 5, 0, 0, 'PENDING', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001007', '00000000-0000-0000-0000-000000000009', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Thu gom phế liệu theo lịch đã hẹn, vui lòng liên hệ trước khi đến.', 'Bảo tàng Điêu khắc Chăm, 2 Tháng 9, Hải Châu, Đà Nẵng', 16.0602000, 108.2231700,
     NOW() + INTERVAL '6 hours', 0, 5, 0, 0, 'SCHEDULED', NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001008', '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Bìa carton khô đã được thu gom, cân và bàn giao cho kho.', 'Khu vực Cẩm Lệ, Đà Nẵng', 16.0150000, 108.2100000,
     NOW() - INTERVAL '3 days', 320000, 5, 16000, 304000, 'DONE', NOW() - INTERVAL '4 days', NOW() - INTERVAL '3 days'),
    ('00000000-0000-0000-0000-000000001009', '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Nhôm phế liệu đã phân loại, hoàn tất cân và bàn giao cho kho.', 'Chợ Cồn, 290 Hùng Vương, Hải Châu, Đà Nẵng', 16.0681700, 108.2145300,
     NOW() - INTERVAL '5 days', 1680000, 5, 84000, 1596000, 'DONE', NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days'),
    ('00000000-0000-0000-0000-000000001021', '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-00000000000c',
     'Đã cân PET, chờ Seller xác nhận.', 'Khu vực Mỹ An, Ngũ Hành Sơn, Đà Nẵng', 16.0355000, 108.2453000,
     NOW() - INTERVAL '3 hours', 600000, 5, 30000, 570000, 'WEIGHED', NOW() - INTERVAL '1 day', NOW()),
    ('00000000-0000-0000-0000-000000001022', '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-00000000000c',
     'Seller đã duyệt cân HDPE, chờ nhân viên bàn giao cho chủ kho.', 'Khu vực Khuê Mỹ, Ngũ Hành Sơn, Đà Nẵng', 16.0127000, 108.2544000,
     NOW() - INTERVAL '1 day', 420000, 5, 21000, 399000, 'SELLER_CONFIRMED', NOW() - INTERVAL '2 days', NOW()),
    ('00000000-0000-0000-0000-000000001023', '00000000-0000-0000-0000-000000000009', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Chủ kho đã gửi tiền, chờ Seller xác nhận.', 'Khu vực Thanh Bình, Hải Châu, Đà Nẵng', 16.0770000, 108.2070000,
     NOW() - INTERVAL '2 days', 360000, 5, 18000, 342000, 'PAYMENT_SENT', NOW() - INTERVAL '3 days', NOW()),
    ('00000000-0000-0000-0000-000000001024', '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-00000000000c',
     'PET đã hoàn tất, bổ sung tồn kho cho lô xuất.', 'Khu vực Hòa Quý, Ngũ Hành Sơn, Đà Nẵng', 15.9830000, 108.2530000,
     NOW() - INTERVAL '6 days', 2000000, 5, 100000, 1900000, 'DONE', NOW() - INTERVAL '7 days', NOW() - INTERVAL '6 days'),
    ('00000000-0000-0000-0000-000000001025', '00000000-0000-0000-0000-000000000009', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Nhôm đã hoàn tất, bổ sung tồn kho cho lô xuất.', 'Khu vực Hòa Cường, Hải Châu, Đà Nẵng', 16.0370000, 108.2210000,
     NOW() - INTERVAL '8 days', 4200000, 5, 210000, 3990000, 'DONE', NOW() - INTERVAL '9 days', NOW() - INTERVAL '8 days'),
    ('00000000-0000-0000-0000-000000001026', '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000004',
     'Carton đã hoàn tất, bổ sung tồn kho cho lô xuất.', 'Khu vực Hòa Xuân, Cẩm Lệ, Đà Nẵng', 16.0010000, 108.2110000,
     NOW() - INTERVAL '10 days', 480000, 5, 24000, 456000, 'DONE', NOW() - INTERVAL '11 days', NOW() - INTERVAL '10 days'),
    ('00000000-0000-0000-0000-000000001027', '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-000000000010', NULL,
     'Thu gom đồ gia dụng hỏng và phế liệu tại nhà, đã gom riêng từng loại.', 'Khu vực Non Nước, Ngũ Hành Sơn, Đà Nẵng', 15.9990000, 108.2740000,
     NOW() + INTERVAL '2 days', 0, 5, 0, 0, 'PENDING', NOW(), NOW())
ON CONFLICT DO NOTHING;

INSERT INTO pickup_request_items (id, pickup_request_id, material_type, weight_kg, price_per_kg, sub_total)
VALUES
    ('00000000-0000-0000-0000-000000001011', '00000000-0000-0000-0000-000000001003', 'PET', 200, 10000, 2000000),
    ('00000000-0000-0000-0000-000000001012', '00000000-0000-0000-0000-000000001004', 'PET', 50, 10000, 500000),
    ('00000000-0000-0000-0000-000000001013', '00000000-0000-0000-0000-000000001008', 'CARDBOARD', 80, 4000, 320000),
    ('00000000-0000-0000-0000-000000001014', '00000000-0000-0000-0000-000000001009', 'ALUMINUM', 60, 28000, 1680000),
    ('00000000-0000-0000-0000-000000001031', '00000000-0000-0000-0000-000000001021', 'PET', 60, 10000, 600000),
    ('00000000-0000-0000-0000-000000001032', '00000000-0000-0000-0000-000000001022', 'HDPE', 35, 12000, 420000),
    ('00000000-0000-0000-0000-000000001033', '00000000-0000-0000-0000-000000001023', 'PAPER', 120, 3000, 360000),
    ('00000000-0000-0000-0000-000000001034', '00000000-0000-0000-0000-000000001024', 'PET', 200, 10000, 2000000),
    ('00000000-0000-0000-0000-000000001035', '00000000-0000-0000-0000-000000001025', 'ALUMINUM', 150, 28000, 4200000),
    ('00000000-0000-0000-0000-000000001036', '00000000-0000-0000-0000-000000001026', 'CARDBOARD', 120, 4000, 480000)
ON CONFLICT DO NOTHING;

-- Hai đơn demo đang chờ Seller/xử lý bàn giao cần đủ snapshot như luồng Employee.
-- Chỉ bổ sung fixture demo còn thiếu, không ghi đè ảnh/lịch sử của đơn đã thao tác thật.
-- Ảnh mẫu được ghi rõ DEMO, không phải bằng chứng camera/GPS thực tế.
INSERT INTO pickup_checkins (pickup_request_id, employee_id, latitude, longitude,
    accuracy_meters, distance_meters, location_recorded_at, photo_taken_at, checked_in_at, image_url, revision)
SELECT p.id, p.accepted_collector_id, p.latitude, p.longitude, 5, 0,
    p.updated_at - INTERVAL '10 minutes', p.updated_at - INTERVAL '10 minutes',
    p.updated_at - INTERVAL '10 minutes', '/demo/collection-checkin.svg', 1
FROM pickup_requests p
WHERE p.id IN ('00000000-0000-0000-0000-000000001021', '00000000-0000-0000-0000-000000001022')
    AND p.status IN ('WEIGHED', 'SELLER_CONFIRMED')
    AND p.checkin_image_url IS NULL
    AND NOT EXISTS (SELECT 1 FROM employee_collection_events e WHERE e.pickup_request_id = p.id)
ON CONFLICT (pickup_request_id) DO NOTHING;

UPDATE pickup_requests p SET checkin_image_url = c.image_url
FROM pickup_checkins c
WHERE p.id = c.pickup_request_id
    AND p.id IN ('00000000-0000-0000-0000-000000001021', '00000000-0000-0000-0000-000000001022')
    AND p.status IN ('WEIGHED', 'SELLER_CONFIRMED')
    AND p.checkin_image_url IS NULL AND c.image_url = '/demo/collection-checkin.svg';

INSERT INTO employee_collection_events (id, pickup_request_id, employee_id, kind, revision,
    from_status, to_status, snapshot_json, created_at)
SELECT gen_random_uuid(), p.id, c.employee_id, 'SUBMITTED', c.revision, 'IN_PROGRESS', 'WEIGHED',
    jsonb_build_object('Items', rows.items, 'GrossAmount', p.gross_amount,
        'PlatformFeePercentage', p.platform_fee_percentage, 'PlatformFeeAmount', p.platform_fee_amount,
        'NetAmount', p.net_amount)::TEXT, p.updated_at
FROM pickup_requests p
JOIN pickup_checkins c ON c.pickup_request_id = p.id AND c.employee_id = p.accepted_collector_id
JOIN LATERAL (
    SELECT jsonb_agg(jsonb_build_object('Id', i.id, 'MaterialType', i.material_type,
        'WeightKg', i.weight_kg, 'PricePerKg', i.price_per_kg, 'SubTotal', i.sub_total)
        ORDER BY i.material_type, i.id) AS items, SUM(i.sub_total) AS gross
    FROM pickup_request_items i WHERE i.pickup_request_id = p.id
) rows ON rows.items IS NOT NULL AND rows.gross = p.gross_amount
WHERE p.id IN ('00000000-0000-0000-0000-000000001021', '00000000-0000-0000-0000-000000001022')
    AND p.status IN ('WEIGHED', 'SELLER_CONFIRMED')
    AND c.image_url = '/demo/collection-checkin.svg' AND p.checkin_image_url = c.image_url
ON CONFLICT (pickup_request_id, kind, revision) DO NOTHING;

-- Một lời mời trực tiếp chờ nhà máy quyết định lô đầu tiên; không seed APPROVED.
INSERT INTO factory_depot_partnerships (id, depot_id, factory_id, status, blocked_by_factory, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000000050', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000020', 'PENDING', FALSE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000051', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000021', 'APPROVED', FALSE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000052', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000022', 'PENDING', FALSE, NOW(), NOW()),
    ('00000000-0000-0000-0000-000000000053', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000021', 'BLOCKED', TRUE, NOW(), NOW())
ON CONFLICT (depot_id, factory_id) DO NOTHING;

INSERT INTO inventory_batches (id, code, depot_id, direct_offer_factory_id, material_type, declared_weight_kg,
                               description, status, image_urls, created_at, updated_at)
VALUES ('00000000-0000-0000-0000-000000001101', 'LX-PET-0001',
        '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000020', 'PET', 100,
        'Lô đầu tiên chờ Eco Plastics nhận; sau QC nhà máy mới quyết định hợp tác lâu dài.',
        'PENDING_APPROVAL', ARRAY[]::TEXT[], NOW(), NOW())
ON CONFLICT DO NOTHING;

-- Hai lô công khai ở hai kho khác nhau, vật liệu khớp danh mục nhận của từng Factory.
INSERT INTO inventory_batches (id, code, depot_id, material_type, declared_weight_kg, description, status, image_urls, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000001102', 'LX-CARTON-0001', '00000000-0000-0000-0000-000000000011', 'CARDBOARD', 50,
     'Bìa carton khô, sạch, đã bó gọn và sẵn sàng giao nhà máy.', 'MARKETPLACE', ARRAY[]::TEXT[], NOW(), NOW()),
    ('00000000-0000-0000-0000-000000001103', 'LX-NHOM-0001', '00000000-0000-0000-0000-000000000011', 'ALUMINUM', 40,
     'Nhôm phế liệu đã phân loại, không lẫn sắt, sẵn sàng bàn giao.', 'MARKETPLACE', ARRAY[]::TEXT[], NOW(), NOW())
ON CONFLICT DO NOTHING;

INSERT INTO inventory_batches (id, code, depot_id, target_factory_id, material_type, declared_weight_kg, description, status, image_urls, created_at, updated_at)
VALUES ('00000000-0000-0000-0000-000000001104', 'LX-NHOM-0002',
        '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000021', 'ALUMINUM', 20,
        'Lô đã được nhà máy nhận theo quan hệ hợp tác có sẵn, sẵn sàng bàn giao tài xế.',
        'TRANSPORT_READY', ARRAY[]::TEXT[], NOW(), NOW())
ON CONFLICT DO NOTHING;

INSERT INTO inventory_batches (id, code, depot_id, direct_offer_factory_id, material_type, declared_weight_kg, description, status, image_urls, created_at, updated_at)
VALUES ('00000000-0000-0000-0000-000000001105', 'LX-CARTON-0002',
        '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000022', 'CARDBOARD', 30,
        'Lô carton đầu tiên được chỉ định Nhà Máy Giấy Miền Trung, chờ nhà máy nhận.',
        'PENDING_APPROVAL', ARRAY[]::TEXT[], NOW(), NOW())
ON CONFLICT DO NOTHING;

INSERT INTO transport_jobs (id, batch_id, status, created_at, updated_at)
VALUES ('00000000-0000-0000-0000-000000001201', '00000000-0000-0000-0000-000000001104', 'PENDING', NOW(), NOW())
ON CONFLICT DO NOTHING;

-- Lịch sử đã giao, đã nhận, cân/KCS và quyết toán để Depot/Factory xem báo cáo.
INSERT INTO inventory_batches (id, code, depot_id, target_factory_id, material_type, declared_weight_kg,
    description, status, actual_weight_kg, factory_received_at, factory_decided_at,
    agreed_price_per_kg, gross_amount, platform_fee_amount, net_amount, payment_reference, settled_at,
    image_urls, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000001111', 'LX-PET-0002', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000020', 'PET', 80,
     'Đã nhận hàng, đang chờ cân tại nhà máy.', 'RECEIVED', NULL, NOW() - INTERVAL '2 days', NULL,
     NULL, NULL, NULL, NULL, NULL, NULL, ARRAY[]::TEXT[], NOW() - INTERVAL '3 days', NOW() - INTERVAL '2 days'),
    ('00000000-0000-0000-0000-000000001112', 'LX-NHOM-0003', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000021', 'ALUMINUM', 40,
     'Đã cân, chờ nhà máy kết luận KCS.', 'WEIGHED', 39, NOW() - INTERVAL '4 days', NULL,
     NULL, NULL, NULL, NULL, NULL, NULL, ARRAY[]::TEXT[], NOW() - INTERVAL '5 days', NOW() - INTERVAL '4 days'),
    ('00000000-0000-0000-0000-000000001113', 'LX-CARTON-0003', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000022', 'CARDBOARD', 35,
     'Đã đạt KCS, đang chờ nhà máy quyết toán.', 'VERIFIED', 34, NOW() - INTERVAL '5 days', NOW() - INTERVAL '4 days',
     NULL, NULL, NULL, NULL, NULL, NULL, ARRAY[]::TEXT[], NOW() - INTERVAL '6 days', NOW() - INTERVAL '4 days'),
    ('00000000-0000-0000-0000-000000001114', 'LX-PET-0003', '00000000-0000-0000-0000-000000000010', '00000000-0000-0000-0000-000000000020', 'PET', 70,
     'Đã quyết toán với Factory, dùng cho báo cáo doanh thu.', 'COMPLETED', 69, NOW() - INTERVAL '9 days', NOW() - INTERVAL '8 days',
     10000, 690000, 34500, 655500, 'CK-PET-0001', NOW() - INTERVAL '7 days', ARRAY[]::TEXT[], NOW() - INTERVAL '10 days', NOW() - INTERVAL '7 days'),
    ('00000000-0000-0000-0000-000000001115', 'LX-NHOM-0004', '00000000-0000-0000-0000-000000000011', '00000000-0000-0000-0000-000000000021', 'ALUMINUM', 30,
     'Lô bị từ chối KCS; hàng chưa được ghi nhận trả về kho.', 'REJECTED', 29, NOW() - INTERVAL '7 days', NOW() - INTERVAL '6 days',
     NULL, NULL, NULL, NULL, NULL, NULL, ARRAY[]::TEXT[], NOW() - INTERVAL '8 days', NOW() - INTERVAL '6 days')
ON CONFLICT DO NOTHING;

INSERT INTO transport_jobs (id, batch_id, driver_id, status, created_at, updated_at)
VALUES
    ('00000000-0000-0000-0000-000000001211', '00000000-0000-0000-0000-000000001111', '00000000-0000-0000-0000-000000000005', 'DELIVERED', NOW() - INTERVAL '3 days', NOW() - INTERVAL '2 days'),
    ('00000000-0000-0000-0000-000000001212', '00000000-0000-0000-0000-000000001112', '00000000-0000-0000-0000-00000000000d', 'DELIVERED', NOW() - INTERVAL '5 days', NOW() - INTERVAL '4 days'),
    ('00000000-0000-0000-0000-000000001213', '00000000-0000-0000-0000-000000001113', '00000000-0000-0000-0000-000000000005', 'DELIVERED', NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days'),
    ('00000000-0000-0000-0000-000000001214', '00000000-0000-0000-0000-000000001114', '00000000-0000-0000-0000-000000000005', 'DELIVERED', NOW() - INTERVAL '10 days', NOW() - INTERVAL '9 days'),
    ('00000000-0000-0000-0000-000000001215', '00000000-0000-0000-0000-000000001115', '00000000-0000-0000-0000-00000000000d', 'DELIVERED', NOW() - INTERVAL '8 days', NOW() - INTERVAL '7 days')
ON CONFLICT DO NOTHING;

INSERT INTO batch_quality_checks (id, batch_id, factory_id, actual_weight_kg, grade, agreed_price_per_kg,
    gross_amount, platform_fee_percentage, platform_fee_amount, net_amount, is_accepted,
    gross_weight_kg, tare_weight_kg, difference_percentage, ticket_number, purity_percent,
    moisture_percent, contamination_percent, quality_note, resolution, invoice_number, invoice_status, created_at)
VALUES
    ('00000000-0000-0000-0000-000000001221', '00000000-0000-0000-0000-000000001112', '00000000-0000-0000-0000-000000000021', 39, 'PENDING', 0,
     0, 0, 0, 0, FALSE, 45, 6, -2.50, 'PC-NHOM-0001', NULL, NULL, NULL,
     'Đã cân, chờ kết luận KCS.', NULL, NULL, NULL, NOW() - INTERVAL '4 days'),
    ('00000000-0000-0000-0000-000000001222', '00000000-0000-0000-0000-000000001113', '00000000-0000-0000-0000-000000000022', 34, 'A', 0,
     0, 0, 0, 0, TRUE, 39, 5, -2.86, 'PC-CARTON-0001', 95, 3, 2,
     'Bìa carton đạt yêu cầu.', NULL, NULL, NULL, NOW() - INTERVAL '4 days'),
    ('00000000-0000-0000-0000-000000001223', '00000000-0000-0000-0000-000000001114', '00000000-0000-0000-0000-000000000020', 69, 'A', 10000,
     690000, 5, 34500, 655500, TRUE, 75, 6, -1.43, 'PC-PET-0001', 97, 2, 1,
     'PET đã đạt KCS và quyết toán; nhà máy có thể tải hóa đơn qua giao diện.', NULL, NULL, NULL, NOW() - INTERVAL '8 days'),
    ('00000000-0000-0000-0000-000000001224', '00000000-0000-0000-0000-000000001115', '00000000-0000-0000-0000-000000000021', 29, 'C', 0,
     0, 0, 0, 0, FALSE, 35, 6, -3.33, 'PC-NHOM-0002', 72, 10, 18,
     'Lẫn tạp chất; chờ hai bên thống nhất hướng trả hàng.', 'RETURN', NULL, NULL, NOW() - INTERVAL '6 days')
ON CONFLICT DO NOTHING;

INSERT INTO notifications (id, user_id, title, message, is_read, created_at, transport_job_id)
VALUES ('00000000-0000-0000-0000-000000001301', '00000000-0000-0000-0000-000000000005',
        'Có lô hàng chờ vận chuyển', 'Lô LX-NHOM-0002 tại điểm thu gom Hải Châu đang chờ tài xế nhận.', FALSE, NOW(),
        '00000000-0000-0000-0000-000000001201')
ON CONFLICT DO NOTHING;

-- Giá tham khảo phát triển cho Admin/Depot/Factory; nguồn được ghi rõ là mẫu.
INSERT INTO market_prices (id, material_type, price_per_kg, effective_date, source, created_at)
VALUES
    ('00000000-0000-0000-0000-000000000060', 'PET', 10000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000061', 'HDPE', 12000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000062', 'PAPER', 3000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000063', 'CARDBOARD', 2500, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000064', 'ALUMINUM', 28000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000065', 'IRON', 12000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000066', 'STEEL', 15000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW()),
    ('00000000-0000-0000-0000-000000000067', 'COPPER', 65000, CURRENT_DATE, 'Bảng giá tham khảo thị trường Đà Nẵng', NOW())
ON CONFLICT DO NOTHING;

-- Seller/Factory đánh giá sau các giao dịch đã hoàn tất; dữ liệu này hiện lên hồ sơ đối tác.
INSERT INTO seller_depot_reviews (id, pickup_request_id, depot_id, rating, comment, created_at)
VALUES
    ('00000000-0000-0000-0000-000000001401', '00000000-0000-0000-0000-000000001003', '00000000-0000-0000-0000-000000000010', 5, 'Nhân viên thu gom đúng giờ.', NOW() - INTERVAL '1 day'),
    ('00000000-0000-0000-0000-000000001402', '00000000-0000-0000-0000-000000001025', '00000000-0000-0000-0000-000000000011', 4, 'Cân và thanh toán rõ ràng.', NOW() - INTERVAL '7 days'),
    ('00000000-0000-0000-0000-000000001403', '00000000-0000-0000-0000-000000001026', '00000000-0000-0000-0000-000000000011', 5, 'Thu gom nhanh.', NOW() - INTERVAL '9 days')
ON CONFLICT DO NOTHING;

INSERT INTO factory_depot_reviews (id, batch_id, factory_id, depot_id, rating, comment, created_at)
VALUES ('00000000-0000-0000-0000-000000001411', '00000000-0000-0000-0000-000000001114',
        '00000000-0000-0000-0000-000000000020', '00000000-0000-0000-0000-000000000010', 5,
        'PET được phân loại sạch, đúng mô tả.', NOW() - INTERVAL '6 days')
ON CONFLICT DO NOTHING;

-- Ghi phí đúng một lần cho mỗi nguồn đã thanh toán, phục vụ báo cáo Admin/Depot.
INSERT INTO platform_transactions (id, source_type, source_id, fee_amount, payer_id, transaction_amount,
                                   fee_percentage, description, created_at)
VALUES
    ('00000000-0000-0000-0000-000000001501', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001003', 100000,
     '00000000-0000-0000-0000-000000000003', 2000000, 5, 'Phí thu gom PET đã hoàn tất.', NOW() - INTERVAL '1 day'),
    ('00000000-0000-0000-0000-000000001502', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001025', 210000,
     '00000000-0000-0000-0000-000000000003', 4200000, 5, 'Phí thu gom nhôm đã hoàn tất.', NOW() - INTERVAL '8 days'),
    ('00000000-0000-0000-0000-000000001503', 'BATCH_ORDER', '00000000-0000-0000-0000-000000001114', 34500,
     '00000000-0000-0000-0000-000000000006', 690000, 5, 'Phí quyết toán lô PET.', NOW() - INTERVAL '7 days'),
    ('00000000-0000-0000-0000-000000001504', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001008', 16000,
     '00000000-0000-0000-0000-000000000003', 320000, 5, 'Phí thu gom carton đã hoàn tất.', NOW() - INTERVAL '3 days'),
    ('00000000-0000-0000-0000-000000001505', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001009', 84000,
     '00000000-0000-0000-0000-000000000003', 1680000, 5, 'Phí thu gom nhôm đã hoàn tất.', NOW() - INTERVAL '5 days'),
    ('00000000-0000-0000-0000-000000001506', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001024', 100000,
     '00000000-0000-0000-0000-000000000003', 2000000, 5, 'Phí thu gom PET đã hoàn tất.', NOW() - INTERVAL '6 days'),
    ('00000000-0000-0000-0000-000000001507', 'PICKUP_REQUEST', '00000000-0000-0000-0000-000000001026', 24000,
     '00000000-0000-0000-0000-000000000003', 480000, 5, 'Phí thu gom carton đã hoàn tất.', NOW() - INTERVAL '10 days')
ON CONFLICT DO NOTHING;

-- Hóa đơn kỳ hiện tại khớp tổng phí đã ghi nhận ở các giao dịch demo phía trên.
INSERT INTO platform_invoices (id, payer_id, period_year, period_month, total_fee_amount, status, created_at)
VALUES
    ('00000000-0000-0000-0000-000000001511', '00000000-0000-0000-0000-000000000003',
     EXTRACT(YEAR FROM CURRENT_DATE)::int,
     EXTRACT(MONTH FROM CURRENT_DATE)::int,
     COALESCE((SELECT SUM(fee_amount) FROM platform_transactions
               WHERE payer_id = '00000000-0000-0000-0000-000000000003'
                 AND created_at >= date_trunc('month', NOW())
                 AND created_at < date_trunc('month', NOW()) + INTERVAL '1 month'), 0), 'PENDING', NOW()),
    ('00000000-0000-0000-0000-000000001512', '00000000-0000-0000-0000-000000000006',
     EXTRACT(YEAR FROM CURRENT_DATE)::int,
     EXTRACT(MONTH FROM CURRENT_DATE)::int,
     COALESCE((SELECT SUM(fee_amount) FROM platform_transactions
               WHERE payer_id = '00000000-0000-0000-0000-000000000006'
                 AND created_at >= date_trunc('month', NOW())
                 AND created_at < date_trunc('month', NOW()) + INTERVAL '1 month'), 0), 'PENDING', NOW())
ON CONFLICT DO NOTHING;

INSERT INTO notifications (id, user_id, title, message, is_read, created_at, pickup_request_id)
VALUES
    ('00000000-0000-0000-0000-000000001311', '00000000-0000-0000-0000-000000000003', 'Đơn chờ thanh toán', 'Đơn 1004 đang chờ chủ kho chuyển tiền.', FALSE, NOW(), '00000000-0000-0000-0000-000000001004'),
    ('00000000-0000-0000-0000-000000001312', '00000000-0000-0000-0000-000000000009', 'Chờ xác nhận đã nhận tiền', 'Chủ kho đã gửi tiền cho đơn 1023.', FALSE, NOW(), '00000000-0000-0000-0000-000000001023'),
    ('00000000-0000-0000-0000-000000001313', '00000000-0000-0000-0000-00000000000c', 'Đơn chờ thu gom', 'Seller mới đã gửi yêu cầu tại Ngũ Hành Sơn.', FALSE, NOW(), '00000000-0000-0000-0000-000000001027')
ON CONFLICT DO NOTHING;

INSERT INTO audit_logs (id, user_id, action, entity_name, entity_id, new_data, created_at)
VALUES
    ('00000000-0000-0000-0000-000000001521', '00000000-0000-0000-0000-000000000001', 'CREATE', 'MarketPrice',
     '00000000-0000-0000-0000-000000000060', '{"materialType":"PET","demo":true}', NOW() - INTERVAL '2 days'),
    ('00000000-0000-0000-0000-000000001522', '00000000-0000-0000-0000-000000000001', 'GENERATE', 'PlatformInvoice',
     '00000000-0000-0000-0000-000000001511', '{"demo":true}', NOW() - INTERVAL '5 days')
ON CONFLICT DO NOTHING;

-- Nhập kho đa nguồn demo: chỉ thêm khi tồn tại kho/chủ kho demo tương ứng.
-- Không đổi trạng thái hay chi phí của phiếu đã được người dùng thao tác.
INSERT INTO depot_stock_receipts
    (id, depot_id, created_by, source_type, reference, status, received_at, purchase_cost,
     costs_confirmed, request_hash, created_at, reviewed_at, reviewed_by)
SELECT '00000000-0000-0000-0000-000000001701', d.id, d.owner_id,
    'EXTERNAL_PURCHASE', 'Lô sắt và ghế thanh lý tại Ngũ Hành Sơn', 'POSTED',
    NOW() - INTERVAL '2 days', 10000000, TRUE, repeat('0', 64),
    NOW() - INTERVAL '2 days', NOW() - INTERVAL '2 days', d.owner_id
FROM depots d WHERE d.id = '00000000-0000-0000-0000-000000000010'
ON CONFLICT DO NOTHING;

INSERT INTO depot_stock_lines
    (id, receipt_id, kind, material_type, name, unit, quantity, reference_price, direct_cost, allocated_cost, condition_note, position)
SELECT v.id::uuid, '00000000-0000-0000-0000-000000001701', v.kind, v.material_type, v.name,
    v.unit, v.quantity, v.reference_price, 0, v.allocated_cost, v.condition_note, v.position
FROM (VALUES
    ('00000000-0000-0000-0000-000000001711', 'MATERIAL', 'IRON', 'Sắt', 'kg', 1000, 6000, 6109091, 'Hàng đã phân loại', 0),
    ('00000000-0000-0000-0000-000000001712', 'REUSABLE', NULL, 'Ghế thanh lý', 'cái', 10, 500000, 5090909, 'Kiểm tra tình trạng trước khi bán', 1)
) AS v(id, kind, material_type, name, unit, quantity, reference_price, allocated_cost, condition_note, position)
WHERE EXISTS (SELECT 1 FROM depot_stock_receipts WHERE id = '00000000-0000-0000-0000-000000001701')
ON CONFLICT DO NOTHING;

INSERT INTO depot_stock_expenses (id, receipt_id, category, description, amount)
SELECT v.id::uuid, '00000000-0000-0000-0000-000000001701', v.category, v.description, v.amount
FROM (VALUES
    ('00000000-0000-0000-0000-000000001721', 'LABOR', 'Công thu gom và bốc xếp', 1000000),
    ('00000000-0000-0000-0000-000000001722', 'FUEL', 'Xăng xe đầu vào phân bổ cho lô', 200000)
) AS v(id, category, description, amount)
WHERE EXISTS (SELECT 1 FROM depot_stock_receipts WHERE id = '00000000-0000-0000-0000-000000001701')
ON CONFLICT DO NOTHING;
-- Đầu ra contract Seller mẫu cho Depot; không thay tính năng đăng lô của TV1.
INSERT INTO liquidation_lots
    (id, seller_id, title, description, scope_details, collection_terms, public_area, address, contact_phone,
     survey_start, survey_end, bidding_start, original_end, bidding_end, collection_deadline, starting_price, bid_increment, status, request_hash)
SELECT v.id::uuid, '00000000-0000-0000-0000-000000000002', v.title,
    'Tài sản thanh lý do bên bán mô tả; cần tự khảo sát hiện trạng.',
    'Khoảng 1.000 kg sắt và 10 ghế còn dùng được; cân/phân loại thực tế sau khi nhận.',
    'Trả giá trọn lô; hai bên tự chuyển tiền và thu gom ngoài hệ thống.',
    'Ngũ Hành Sơn, Đà Nẵng', 'Khu vực đường Châu Thị Vĩnh Tế, Ngũ Hành Sơn, Đà Nẵng', '0911111111',
    NOW() - INTERVAL '1 day', v.survey_end, v.bidding_start, v.bidding_end, v.bidding_end,
    NOW() + INTERVAL '7 days', 10000000, 100000, 'PUBLISHED', 'DEMO-CONTRACT-V1'
FROM (VALUES
    ('00000000-0000-0000-0000-000000001801', 'Lô khách sạn đang khảo sát', NOW() + INTERVAL '1 day', NOW() + INTERVAL '2 days', NOW() + INTERVAL '3 days'),
    ('00000000-0000-0000-0000-000000001802', 'Lô thiết bị đang mở trả giá', NOW() - INTERVAL '2 hours', NOW() - INTERVAL '1 hour', NOW() + INTERVAL '1 day')
) AS v(id, title, survey_end, bidding_start, bidding_end)
WHERE EXISTS (SELECT 1 FROM users WHERE id = '00000000-0000-0000-0000-000000000002' AND role = 'SELLER')
ON CONFLICT DO NOTHING;

INSERT INTO liquidation_participations (id, lot_id, owner_id, depot_id, registered_at, survey_declared_at)
SELECT '00000000-0000-0000-0000-000000001811', '00000000-0000-0000-0000-000000001802',
    '00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-000000000010', NOW() - INTERVAL '3 hours', NOW() - INTERVAL '2 hours'
WHERE EXISTS (SELECT 1 FROM liquidation_lots WHERE id = '00000000-0000-0000-0000-000000001802')
    AND EXISTS (SELECT 1 FROM depots WHERE id = '00000000-0000-0000-0000-000000000010' AND owner_id = '00000000-0000-0000-0000-000000000003')
ON CONFLICT DO NOTHING;
END IF;
END;
$retrack_seed$;
-- Bộ đơn tự nhận cũ đã ngừng seed; giữ lịch sử trên DB đã dùng.


-- RETRACK_DISPATCH_DEMO_SEED_BEGIN

-- RETRACK_DISPATCH_DEMO_SEED_END

-- RETRACK_AUTO_DISPATCH_BULK_SEED_BEGIN
-- Một nguồn seed; ngày cố định để test có thể lặp. Chỉ sửa demo_day khi đổi ngày demo.
-- Địa chỉ/tọa độ tra cứu Goong Place Detail 27/11/2026, không cộng lệch tọa độ.
-- Người bán và nội dung là dữ liệu thử, không phải yêu cầu thật tại các địa chỉ này.
DO $auto_dispatch_bulk$
DECLARE
 demo_day date := DATE '2026-12-07';
 depot uuid;emp uuid;seller uuid;owner uuid;employee_hash text;seller_hash text;
 n integer;j integer;k integer;order_no integer;point record;day_start timestamptz;scheduled timestamptz;
 employee_names text[] := ARRAY['Lê Hoàng Phúc','Trần Minh Quân','Nguyễn Đức Thành','Phạm Quốc Huy','Võ Thanh Tùng','Nguyễn Anh Khoa','Đặng Thu Trang','Hoàng Đức Hải','Bùi Thị Hạnh','Đỗ Thanh Bình'];
 seller_names text[] := ARRAY[
  'Nguyễn Thị Mai','Trần Văn Sơn','Lê Thu Hà','Phạm Ngọc Anh','Võ Thị Hương','Đặng Quốc Bảo','Hoàng Thanh Bình','Bùi Thị Loan','Đỗ Minh Khang','Ngô Thị Thảo',
  'Hồ Văn Phúc','Dương Hải Yến','Nguyễn Thanh Tâm','Trần Ngọc Linh','Lê Hoàng Nam','Phạm Thu Thủy','Võ Minh Đức','Đặng Thị Ánh','Hoàng Văn Dũng','Bùi Thanh Hằng',
  'Đỗ Quang Vinh','Ngô Minh Châu','Hồ Thị Bích','Dương Văn Hậu','Nguyễn Văn Hòa','Trần Thị Bích Ngọc','Lê Minh Tuấn','Phạm Thị Kiều','Võ Quang Huy','Đặng Thị Kim Oanh',
  'Hoàng Ngọc Sơn','Bùi Văn Tấn','Đỗ Thị Thu Hiền','Ngô Văn Lợi','Hồ Thị Mỹ Linh','Dương Quốc Trung','Nguyễn Thị Kim Anh','Trần Đức Thịnh','Lê Thị Phương Thảo','Phạm Văn Hào',
  'Võ Thị Thanh Nhàn','Đặng Minh Hiếu','Hoàng Thị Kim Chi','Bùi Quốc Khánh','Đỗ Văn Cường','Ngô Thị Kim Dung','Hồ Minh Nhật','Dương Thị Thanh Xuân','Nguyễn Xuân Trường','Trần Thị Hồng Nhung',
  'Lê Văn Khánh','Phạm Thị Bảo Trâm','Võ Đức Trọng','Đặng Thị Hải Yến','Hoàng Minh Khôi','Bùi Thị Ngọc Bích','Đỗ Hoàng Long','Ngô Thanh Tùng','Hồ Thị Minh Thư','Dương Minh Khoa',
  'Nguyễn Hữu Nghĩa','Trần Thị Tuyết Mai','Lê Quang Dũng','Phạm Thị Mỹ Duyên','Võ Văn Lộc','Đặng Hoàng Anh','Hoàng Thị Thu Trang','Bùi Minh Trí','Đỗ Thị Mỹ Hạnh','Ngô Quốc Hưng',
  'Hồ Văn Tài','Dương Thị Lan Anh','Nguyễn Thị Thanh Trúc','Trần Văn Đạt','Lê Thị Ngọc Hân','Phạm Hữu Phước','Võ Thị Kim Ngân','Đặng Văn Toàn','Hoàng Quốc Đạt','Bùi Thị Thu Phương',
  'Đỗ Ngọc Hải','Ngô Thị Hồng Hạnh','Hồ Đức Thắng','Dương Văn Kiên','Nguyễn Minh Quân','Trần Thị Thúy Nga','Lê Đức Mạnh','Phạm Thị Diễm My','Võ Hoàng Minh','Đặng Thị Minh Nguyệt',
  'Hoàng Văn Sang','Bùi Thị Yến Nhi','Đỗ Gia Huy','Ngô Văn Thành','Hồ Thị Thanh Vân','Dương Thị Ngọc Ánh','Nguyễn Quốc Cường','Trần Minh Đức','Lê Thị Bích Thủy','Phạm Thanh Hải',
  'Võ Thị Cẩm Tú','Đặng Công Minh','Hoàng Thị Ánh Tuyết','Bùi Văn Lâm','Đỗ Thị Kim Phượng','Ngô Đình Phong','Hồ Thị Kim Liên','Dương Hoàng Nam','Nguyễn Thị Khánh Linh','Trần Hoàng Lâm',
  'Lê Văn Khanh','Phạm Thị Ngọc Lan','Võ Quốc Thịnh','Đặng Thị Thanh Tâm','Hoàng Gia Bảo','Bùi Thị Mỹ Dung','Đỗ Thanh Sang','Ngô Thị Bảo Ngọc','Hồ Anh Tuấn','Dương Thị Thu Hà',
  'Nguyễn Đức Duy','Trần Thị Kiều Trang','Lê Minh Nhật','Phạm Văn Trung','Võ Thị Ngọc Trâm','Đặng Thanh Phong','Hoàng Thị Bích Thảo','Bùi Văn Hào','Đỗ Thị Hồng Vân','Ngô Quang Minh',
  'Hồ Thị Kim Tuyến','Dương Thanh Sơn','Nguyễn Thị Minh Anh','Trần Quốc Khánh','Lê Hoàng Vũ','Phạm Thị Thùy Linh','Võ Văn Nhân','Đặng Thị Tố Uyên','Hoàng Đình Khôi','Bùi Thị Thanh Thảo',
  'Đỗ Văn Hải','Ngô Thị Phương Anh','Hồ Thanh Liêm','Dương Thị Bích Loan','Nguyễn Tuấn Kiệt','Trần Thị Kim Chi','Lê Đình Hiếu','Phạm Thị Thanh Loan','Võ Minh Nhật','Đặng Thị Hồng Thắm',
  'Hoàng Hữu Tài','Bùi Thị Diễm Quỳnh','Đỗ Minh Tâm','Ngô Thị Mỹ Lệ','Hồ Quốc Việt','Dương Văn Thắng','Nguyễn Thị Quỳnh Như','Trần Anh Quân','Lê Thị Kim Hoa','Phạm Đình Khang'
 ];
 descriptions text[] := ARRAY['Tôi có thùng carton sau khi nhập hàng, đã gấp và buộc gọn.','Nhờ thu gom chai nước suối và lon nhôm, tôi đã để riêng.','Gia đình có sách giáo khoa cũ và giấy báo đóng trong bao.','Cửa hàng vừa thay kệ, có một số thanh sắt tháo rời.','Có nồi nhôm và chậu nhựa cũ, vui lòng gọi trước.','Văn phòng dọn giấy in cũ, có người hỗ trợ mang xuống.','Tôi có bìa carton và hộp giấy sạch đã xếp cạnh cửa.','Có dây điện cũ và vài đồ kim loại nhỏ cần thu mua.','Nhờ đến xem chai nhựa và can nhựa rỗng đã rửa sạch.','Gia đình dọn kho có giấy vụn và lon nước ngọt, gọi trước giúp tôi.','Tôi có vài bao vỏ chai nước và giấy bìa, đã để riêng ở cửa.','Cần thu mua sách cũ và giấy in, vui lòng báo trước khi đến.','Cửa hàng có lon nhôm sạch và vỏ hộp, đã đóng gọn trong túi.','Gia đình thay đồ dùng có chậu nhôm và mấy thanh sắt nhỏ.','Tôi có thùng carton sau khi nhận hàng, có người phụ mang ra xe.','Nhờ đến cân bao giấy vụn và chai nhựa, tôi có mặt theo giờ hẹn.'];
BEGIN
 IF current_setting('retrack.seed_demo',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
 SELECT password_hash INTO employee_hash FROM users WHERE email='employee.dispatch01@retrack.test';
 SELECT password_hash INTO seller_hash FROM users WHERE email='nguyenlanviet224@gmail.com';
 SELECT id INTO owner FROM users WHERE email='giango9981@gmail.com' AND role='DEPOT_OWNER';
 IF employee_hash IS NULL OR seller_hash IS NULL OR owner IS NULL THEN RAISE EXCEPTION 'Thiếu tài khoản nguồn seed'; END IF;
 day_start := demo_day::timestamp AT TIME ZONE 'Asia/Ho_Chi_Minh';
 FOR k IN 1..2 LOOP
  depot := ('fa100000-0000-4000-8000-' || lpad(k::text,12,'0'))::uuid;
  INSERT INTO depots(id,owner_id,name,address,latitude,longitude,rating,verification_status,created_at)
  VALUES(depot,owner,CASE WHEN k=1 THEN 'Kho Thu Mua Thành Đạt' ELSE 'Kho Tái Chế Minh Phát' END,
   CASE WHEN k=1 THEN 'Khu vực Hòa Khánh, Đà Nẵng' ELSE 'Khu vực Hòa Quý, Đà Nẵng' END,
   CASE WHEN k=1 THEN 16.0746638 ELSE 15.9874125 END,CASE WHEN k=1 THEN 108.1506880 ELSE 108.2562344 END,
   0,'APPROVED',CURRENT_TIMESTAMP) ON CONFLICT(id) DO NOTHING;
 END LOOP;
 FOR n IN 1..10 LOOP
  emp := CASE WHEN n=1 THEN '00000000-0000-0000-0000-000000000004'::uuid WHEN n=6 THEN '00000000-0000-0000-0000-00000000000c'::uuid ELSE ('fa200000-0000-4000-8000-' || lpad(n::text,12,'0'))::uuid END;
  depot := ('fa100000-0000-4000-8000-' || lpad((CASE WHEN n<=5 THEN 1 ELSE 2 END)::text,12,'0'))::uuid;
  INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
  VALUES(emp,'employee.dispatch' || lpad(n::text,2,'0') || '@retrack.test',employee_hash,'DEPOT_EMPLOYEE',employee_names[n],'090970' || lpad(n::text,4,'0'),true,CURRENT_TIMESTAMP,CURRENT_TIMESTAMP) ON CONFLICT(id) DO NOTHING;
  INSERT INTO depot_staffs(id,depot_id,user_id,staff_type,is_active)
  VALUES(('fa300000-0000-4000-8000-' || lpad(n::text,12,'0'))::uuid,depot,emp,'DEPOT_EMPLOYEE',true) ON CONFLICT(id) DO NOTHING;
 END LOOP;
 FOR n IN 1..160 LOOP
  seller := ('fa400000-0000-4000-8000-' || lpad(n::text,12,'0'))::uuid;
  INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
  VALUES(seller,CASE WHEN n<=20 THEN 'seller.dispatch' || lpad(n::text,2,'0') || '@retrack.test' ELSE 'seller.pickup' || lpad(n::text,3,'0') || '@retrack.test' END,seller_hash,'SELLER',seller_names[n],'090960' || lpad(n::text,4,'0'),true,CURRENT_TIMESTAMP,CURRENT_TIMESTAMP) ON CONFLICT(id) DO NOTHING;
 END LOOP;
 -- Không seed ca/phân công; mỗi vùng 16 đơn (4 linh hoạt + 2 đơn mỗi khung giờ).
 -- Giữ nguyên ID 001–100; bổ sung ID 101–160 để không đổi danh tính đơn cũ.
 -- Worker tự lập kế hoạch từ nhu cầu trong ngày.
 FOR point IN SELECT * FROM (VALUES
  (1,1,'ATM Ngân hàng Công Thương Việt Nam, 54 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0735824,108.1498739),
  (1,2,'ATM Ngân hàng Sài Gòn Công Thương, 54 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0735973,108.1498679),
  (1,3,'ATM Ngân hàng TMCP Quốc Dân, 171 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0769944,108.1481673),
  (1,4,'ATM Ngân hàng Đầu tư & Phát triển Việt Nam, 54 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0736137,108.1498612),
  (1,5,'Bún Chả Cá Hằng, 18 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0723487,108.1503628),
  (1,6,'Cafe Ánh Dương, 74 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0743172,108.1495511),
  (1,7,'DongA Bank, 79 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0742287,108.1493004),
  (1,8,'Quán cơm Bà Bảy, 216 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0796242,108.1473798),
  (1,9,'Quán cơm Bà Sáu, 173 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0779089,108.1477853),
  (1,10,'Quán phở Nhung, 138 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0770645,108.1484194),
  (2,1,'ATM Ngân hàng An Bình, 159 Tôn Đức Thắng, Phường Hòa An, Quận Cẩm Lệ, Thành phố Đà Nẵng',16.0582418,108.1735174),
  (2,2,'ATM Ngân hàng Đại Tín, 158 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0583847,108.1732561),
  (2,3,'Ai Da Nang, 380 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0581036,108.1659573),
  (2,4,'CB Tôn Đức Thắng, 158 Tôn Đức Thắng, Hoà Minh, Liên Chiểu, Đà Nẵng',16.0584252,108.1732745),
  (2,5,'Café 76 Tôn Đức Tháng, Hòa Minh, Liên Chiểu, Đà Nẵng',16.0602104,108.1760869),
  (2,6,'Cửa Hàng Tọa Ánh, 219 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0567122,108.1715331),
  (2,7,'Mỳ Quảng Bà Năm, 289 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0561403,108.1687030),
  (2,8,'Tạp hóa Thanh Vân, 335 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0565224,108.1675268),
  (2,9,'VNPT Đà Nẵng, 244 Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0564372,108.1701961),
  (2,10,'Xe Lăn Đà Nẵng, 316 Tôn Đức Thắng, Hoà Minh, Liên Chiểu, Đà Nẵng',16.0568061,108.1677321),
  (3,1,'An Khang, Nam Ô 1, Hòa Hiệp Nam, Liên Chiểu, Đà Nẵng',16.1057190,108.1323130),
  (3,2,'Hoang Long, Nam Ô 1, Hòa Hiệp Nam, Liên Chiểu, Đà Nẵng',16.1145101,108.1273885),
  (3,3,'My Hồng, Nam Ô 1, Hòa Hiệp Nam, Liên Chiểu, Đà Nẵng',16.1120635,108.1296115),
  (3,4,'Nam Hòa Phát, Nam Ô 1, Hòa Hiệp Nam, Liên Chiểu, Đà Nẵng',16.1110565,108.1296645),
  (3,5,'Nam Ô 1, Hải Vân, Đà Nẵng',16.1102184,108.1295260),
  (3,6,'Nam Ô 2, Phường Hòa Hiệp Nam, Quận Liên Chiểu, Thành phố Đà Nẵng',16.1123438,108.1306594),
  (3,7,'Nam Ô 3, Phường Hòa Hiệp Nam, Quận Liên Chiểu, Thành phố Đà Nẵng',16.1164111,108.1287784),
  (3,8,'Nam Ô Garden, 5 Ngô Xuân Thu, Street, Liên Chiểu, Đà Nẵng',16.1221087,108.1204185),
  (3,9,'Nam Ô Heritage, Nguyễn Tất Thành, Nam Ô 1, Liên Chiểu, Đà Nẵng',16.1105875,108.1324173),
  (3,10,'Nam Ô, Nyam Nyam Alley, Xuân Thiều 7, Liên Chiểu, Đà Nẵng',16.1057327,108.1366370),
  (4,1,'295 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0667397,108.2116323),
  (4,2,'ATM Ngân hàng An Bình, 195 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0675634,108.2159440),
  (4,3,'ATM Ngân hàng Kiên Long, 222 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0679005,108.2166585),
  (4,4,'ATM Ngân hàng Quân Đội, 358 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0670108,108.2123945),
  (4,5,'ATM Ngân hàng Á Châu, 308 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0672060,108.2134814),
  (4,6,'ATM Ngân hàng Đông Á, 103 Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0680081,108.2180059),
  (4,7,'Chi nhánh Chi Lăng - Ngân hàng Agribank, 188 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0680714,108.2174703),
  (4,8,'Go!Đà Nẵng, 255-257 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0669669,108.2134631),
  (4,9,'Hoa vải Dung Anh, 180 Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0681311,108.2179138),
  (4,10,'Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0680260,108.2176058),
  (5,1,'ATM Ngân hàng TMCP Hàng hải Việt Nam, Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0687036,108.2247860),
  (5,2,'Anh ngữ HACIC, 59 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0713644,108.2241733),
  (5,3,'Beauty Nail, 54 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0707810,108.2239011),
  (5,4,'Chi nhánh Đà Nẵng - Ngân hàng BIDV, 40-42 Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0686920,108.2237654),
  (5,5,'Chợ Hàn, 119 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0682177,108.2241994),
  (5,6,'Cộng Spa & Nail, 80 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0697519,108.2239163),
  (5,7,'Hoa Quỳnh Mai, 137 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0673710,108.2238753),
  (5,8,'Hoa tươi Đạm Nhã 2, 142 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0678096,108.2237144),
  (5,9,'Hoa tươi Đạm Nhã 3, 139 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0672836,108.2238620),
  (5,10,'Mr. Pizza, 63 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0712282,108.2241883),
  (6,1,'Mân Quang 8, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0917920,108.2423167),
  (6,2,'Tân Phú 1, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0846823,108.2453444),
  (6,3,'Tân Phú 2, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0842764,108.2449545),
  (6,4,'Tân Thái 1, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0886023,108.2462504),
  (6,5,'Tân Thái 10, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0865223,108.2438526),
  (6,6,'Tân Thái 2, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0888285,108.2456463),
  (6,7,'Tân Thái 3, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0884918,108.2451628),
  (6,8,'Tân Thái 4, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0873717,108.2456942),
  (6,9,'Tân Thái 5, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0866945,108.2449168),
  (6,10,'Tân Thái 6, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0862941,108.2458670),
  (7,1,'Mỹ An 1, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0513026,108.2363612),
  (7,2,'Mỹ An 10, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0423959,108.2371888),
  (7,3,'Mỹ An 11, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0420158,108.2388343),
  (7,4,'Mỹ An 12, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0416069,108.2390170),
  (7,5,'Mỹ An 14, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0412478,108.2378539),
  (7,6,'Mỹ An 15, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0402650,108.2381677),
  (7,7,'Mỹ An 18, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0380128,108.2392871),
  (7,8,'Mỹ An 19, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0384824,108.2384613),
  (7,9,'Mỹ An 2, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0493708,108.2362037),
  (7,10,'Mỹ An 20, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0380109,108.2386044),
  (8,1,'A25 Xô Viết Nghệ Tĩnh, Phường Khuê Trung, Quận Cẩm Lệ, Thành phố Đà Nẵng',16.0318673,108.2132367),
  (8,2,'Bình Đinh Quán 5, 155 Xô Viết Nghệ Tĩnh, Khuê Trung, Cẩm Lệ, Đà Nẵng',16.0314673,108.2109838),
  (8,3,'Bảo hiểm xã hội Thành phố Đà Nẵng, 43 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0320507,108.2185334),
  (8,4,'Chicken Plus Xô Viết Nghệ Tĩnh - Đà Nẵng, 70 Xô Viết Nghệ Tĩnh, Hoà Cường Nam, Hải Châu, Đà Nẵng',16.0327572,108.2203125),
  (8,5,'Coffee Ngược Nắng, 42 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0328704,108.2218987),
  (8,6,'Công Nghệ Đức Pháp - Đà Nẵng, 87 Xô Viết Nghệ Tĩnh, Khuê Trung, Cẩm Lệ, Đà Nẵng',16.0316629,108.2142891),
  (8,7,'Cơm Bình Dân, 262 Xô Viết Nghệ Tĩnh, Khuê Trung, Cẩm Lệ, Đà Nẵng',16.0318906,108.2127660),
  (8,8,'Du Cafe Koi Đà Nẵng, 152 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0322907,108.2169796),
  (8,9,'GenZ Cinema Đà Nẵng, 164 Xô Viết Nghệ Tĩnh, Hòa Cường Nam, Hải Châu, Đà Nẵng',16.0324131,108.2167044),
  (8,10,'Horemart Đà Nẵng, 1249-1250 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0320815,108.2151964),
  (9,1,'Bá Giáng 1, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9888598,108.2357679),
  (9,2,'Bá Giáng 3, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9876310,108.2366143),
  (9,3,'Bá Giáng 6, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9860093,108.2377391),
  (9,4,'Bá Giáng 7, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9856126,108.2380193),
  (9,5,'Bá Giáng 8, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9848355,108.2366231),
  (9,6,'Hòa Bình 1, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9891809,108.2304434),
  (9,7,'Hòa Bình 2, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9885835,108.2309362),
  (9,8,'Hòa Bình 3, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9891028,108.2311652),
  (9,9,'Hòa Bình 4, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9895114,108.2318787),
  (9,10,'Hòa Bình 5, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9900255,108.2316856),
  (10,1,'Túy Loan 1, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9895584,108.1421538),
  (10,2,'Túy Loan 2, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9895038,108.1417190),
  (10,3,'Túy Loan 3, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9891278,108.1403249),
  (10,4,'Túy Loan 4, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9902877,108.1401513),
  (10,5,'Túy Loan 5, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9904001,108.1396820),
  (10,6,'Túy Loan 6, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9906185,108.1391022),
  (10,7,'Túy Loan 7, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9908884,108.1385871),
  (10,8,'Túy Loan 8, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9911103,108.1379213),
  (10,9,'Túy Loan 9, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9913581,108.1372661),
  (10,10,'Túy Loan Tây 1, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9976268,108.1357790),
  (1,11,'ATM Ngân hàng Phương Đông, Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0773036,108.1480878),
  (1,12,'ATM Ngân hàng Đông Á, Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0719988,108.1501861),
  (1,13,'Quán Trang, Nguyễn Lương Bằng, Phường Hòa Hiệp Nam, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0917321,108.1418001),
  (1,14,'Quế Sơn quán 2, 106 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0755235,108.1490714),
  (1,15,'Sân bóng Sư Phạm, Tôn Đức Thắng, Hòa Khánh Nam, Liên Chiểu, Đà Nẵng',16.0616806,108.1582446),
  (1,16,'Tiệm tóc A Hùng, 80 Nguyễn Lương Bằng, Phường Hòa Khánh Bắc, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0744236,108.1494993),
  (2,11,'Bến Xe Trung Tâm Đà Nẵng, Tôn Đức Thắng, Liên Chiểu, Đà Nẵng',16.0565364,108.1725454),
  (2,12,'Cây Xăng, Tôn Đức Thắng, Hòa Minh, Liên Chiểu, Đà Nẵng',16.0572385,108.1717891),
  (2,13,'Cầu Đa Cô, Tôn Đức Thắng, Hòa Khánh, Đà Nẵng',16.0603151,108.1627108),
  (2,14,'Hoà Minh, Tôn Đức Thắng, Hòa Minh, Liên Chiểu, Đà Nẵng',16.0593318,108.1641698),
  (2,15,'Tôn Đức Thắng, An Khê, Đà Nẵng',16.0610319,108.1778739),
  (2,16,'Tôn Đức Thắng, Phường Hòa Minh, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0598782,108.1633243),
  (3,11,'Cầu Nam Ô, Hải Vân, Đà Nẵng',16.1216089,108.1224705),
  (3,12,'Cầu đường sắt Nam Ô, Cầu Nam Ô, Liên Chiểu, Đà Nẵng',16.1211106,108.1232106),
  (3,13,'Nam Ô - P, Hòa Hiệp Nam, Liên Chiểu, Đà Nẵng',16.1083842,108.1283138),
  (3,14,'Nam ô, Hòa Hiệp Bắc, Liên Chiểu, Đà Nẵng',16.1242381,108.1223272),
  (3,15,'Nguyễn Lương Bằng, Nam Ô 1, Hải Vân, Đà Nẵng',16.1110830,108.1294404),
  (3,16,'Nguyễn Lương Bằng, Phường Hòa Hiệp Nam, Quận Liên Chiểu, Thành phố Đà Nẵng',16.0961057,108.1373637),
  (4,11,'Phòng giao dịch Cầu Vồng - Ngân hàng ACB, 308 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0672034,108.2134712),
  (4,12,'Phòng giao dịch Hùng Vương - Ngân hàng ABBank, 195 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0675709,108.2159421),
  (4,13,'Quán Má Nụ, 200 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0680141,108.2171979),
  (4,14,'Quán bún Bà Ba, 265 Hùng Vương, Vĩnh Trung, Thanh Khê, Đà Nẵng',16.0668462,108.2122659),
  (4,15,'Shop No Bi Na, 189 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0676062,108.2160727),
  (4,16,'Viễn Thông A, 197 Hùng Vương, Phường Hải Châu 2, Quận Hải Châu, Thành phố Đà Nẵng',16.0675450,108.2159143),
  (5,11,'Phòng giao dịch Hùng Vương - Ngân hàng NCB, 46 Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0687054,108.2236402),
  (5,12,'Quán bún Xương, 89 Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0695627,108.2241070),
  (5,13,'Sảnh Hùng Vương, Nhà hát Trưng Vương, 86 Hùng Vương, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0686907,108.2207116),
  (5,14,'Tiệm Nhà Uyên Nhi, 215/1 Trần Phú, Phường Phước Ninh, Quận Hải Châu, Thành phố Đà Nẵng',16.0645444,108.2236059),
  (5,15,'Trần Phú, Phường Hải Châu 1, Quận Hải Châu, Thành phố Đà Nẵng',16.0716326,108.2237960),
  (5,16,'Tàu hủ xe Lam, 176 Trần Phú, Phường Phước Ninh, Quận Hải Châu, Thành phố Đà Nẵng',16.0656467,108.2234856),
  (6,11,'Cao Bá Nhạ, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0876288,108.2397881),
  (6,12,'Dã Tượng, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0903383,108.2413908),
  (6,13,'Hồ Sĩ Phấn, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0912516,108.2389901),
  (6,14,'Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0893496,108.2400910),
  (6,15,'Phạm Vấn, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0868453,108.2447873),
  (6,16,'Tân An, Phường Mân Thái, Quận Sơn Trà, Thành phố Đà Nẵng',16.0900035,108.2469297),
  (7,11,'Mỹ An 21, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0371329,108.2388667),
  (7,12,'Mỹ An 22, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0384906,108.2404219),
  (7,13,'Mỹ An 3, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0496102,108.2347745),
  (7,14,'Mỹ An 4, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0490318,108.2349702),
  (7,15,'Mỹ An 5, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0483855,108.2364963),
  (7,16,'Mỹ An 6, Phường Mỹ An, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',16.0479935,108.2354191),
  (8,11,'GAS PETROL ĐÀ NẴNG, Xô Viết Nghệ Tĩnh, Khuê Trung, Cẩm Lệ, Đà Nẵng',16.0314045,108.2117984),
  (8,12,'Huỳnh Văn Ninh, Xô Viết Nghệ Tĩnh, Hòa Cường, Hòa Cường Nam, Hải Châu, Đà Nẵng',16.0331504,108.2237515),
  (8,13,'Hải quan Đà Nẵng, 65-67 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0316965,108.2155531),
  (8,14,'Max English Đà Nẵng, 11 Xô Viết Nghệ Tĩnh, Hoà Cường Nam, Hải Châu, Đà Nẵng',16.0326893,108.2235961),
  (8,15,'Ngã ba Xô Viết Nghệ Tĩnh, Xô Viết Nghệ Tĩnh, Khuê Trung, Cẩm Lệ, Đà Nẵng',16.0313143,108.2087868),
  (8,16,'Tòa nhà WINHOUSE Đà Nẵng, 51 Xô Viết Nghệ Tĩnh, Phường Hòa Cường Nam, Quận Hải Châu, Thành phố Đà Nẵng',16.0319890,108.2171836),
  (9,11,'Bá Tùng, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9924776,108.2413558),
  (9,12,'Hòa Bình 6, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9886793,108.2318371),
  (9,13,'Hòa Bình 7, Khu Tái định cư Bá Tùng 2, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9886141,108.2323258),
  (9,14,'Khuê Đông, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9862713,108.2349504),
  (9,15,'Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9755595,108.2357244),
  (9,16,'Thái Văn A, Khu Tái định cư Bá Tùng 1, Phường Hòa Quý, Quận Ngũ Hành Sơn, Thành phố Đà Nẵng',15.9873595,108.2374414),
  (10,11,'Chợ Túy Loan, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9903511,108.1409952),
  (10,12,'Cầu Túy Loan, Xã Hòa Nhơn, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9932341,108.1439149),
  (10,13,'Cầu Đỏ - Túy Loan, Phường Hòa Thọ Tây, Quận Cẩm Lệ, Thành phố Đà Nẵng',15.9963931,108.1652894),
  (10,14,'Làng cổ Túy Loan, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9975710,108.1365480),
  (10,15,'Tuý Loan, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9914133,108.1425754),
  (10,16,'Túy Loan Tây 2, Xã Hòa Phong, Huyện Hòa Vang, Thành phố Đà Nẵng',15.9973734,108.1303931)
 ) AS v(region_index,order_index,address,lat,lng)
 LOOP
  n := point.region_index;j := point.order_index;
  order_no := CASE WHEN j<=10 THEN (n-1)*10+j ELSE 100+(n-1)*6+j-10 END;
  depot := ('fa100000-0000-4000-8000-' || lpad((CASE WHEN n<=5 THEN 1 ELSE 2 END)::text,12,'0'))::uuid;
  seller := ('fa400000-0000-4000-8000-' || lpad(order_no::text,12,'0'))::uuid;
  scheduled := CASE WHEN j<=4 THEN NULL ELSE day_start + make_interval(hours => CASE WHEN j<=10 THEN 11+2*((j-5)/2) WHEN j<=14 THEN 7+2*((j-11)/2) ELSE 17 END) END;
  INSERT INTO pickup_requests(id,seller_id,target_depot_id,description,address,latitude,longitude,
   preferred_datetime,preferred_end_datetime,collection_date,status,gross_amount,platform_fee_percentage,platform_fee_amount,net_amount,created_at,updated_at)
  VALUES(('fa500000-0000-4000-8000-' || lpad(order_no::text,12,'0'))::uuid,seller,depot,
   descriptions[j] || ' Vui lòng liên hệ ' || seller_names[order_no] || ' trước khi đến.',point.address,point.lat,point.lng,scheduled,scheduled+interval '2 hours',demo_day,'PENDING',0,5,0,0,
   day_start+interval '6 hours',CURRENT_TIMESTAMP) ON CONFLICT(id) DO NOTHING;
 END LOOP;
 RAISE NOTICE '160 đơn ngày %, 10 nhân viên (01–05 Thành Đạt, 06–10 Minh Phát), 160 Seller riêng biệt. Mỗi vùng 4 đơn linh hoạt và 2 đơn/mỗi khung 07–09, 09–11, 11–13, 13–15, 15–17, 17–19. Không reset lịch sử.',demo_day;
END $auto_dispatch_bulk$;
-- RETRACK_AUTO_DISPATCH_BULK_SEED_END

-- RETRACK_DRIVER_POOL_SEED_BEGIN
DO $retrack_driver_pool_seed$
DECLARE
    driver_email text := 'driver@retrack.vn';
    -- Để NULL: chọn nhà máy hoạt động có tọa độ và nhận PET, ưu tiên gần kho.
    chosen_factory_id uuid := NULL;
    v_driver uuid; v_depot uuid; v_factory uuid;
    v_address text; v_lat numeric; v_lng numeric;
    v_batch uuid; v_job uuid; v_notice uuid;
    v_kg numeric; i integer;
BEGIN
    IF current_setting('retrack.seed_demo', true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
    IF to_regclass('notifications') IS NULL THEN
        RAISE EXCEPTION 'Chưa có schema ReTrack. Dựng schema trước khi seed.';
    END IF;
    SELECT u.id, d.id, d.address, d.latitude, d.longitude
    INTO v_driver, v_depot, v_address, v_lat, v_lng
    FROM users u JOIN depot_staffs s ON s.user_id = u.id
    JOIN depots d ON d.id = s.depot_id JOIN users owner_user ON owner_user.id = d.owner_id
    WHERE u.email = driver_email AND u.role = 'DRIVER' AND u.is_active
      AND s.staff_type = 'DRIVER' AND s.is_active
      AND owner_user.role = 'DEPOT_OWNER' AND owner_user.is_active
    ORDER BY s.id LIMIT 1;
    IF v_driver IS NULL THEN RAISE EXCEPTION 'Thiếu Driver hoạt động hoặc liên kết kho: %', driver_email; END IF;
    IF v_lat IS NULL OR v_lng IS NULL OR v_lat NOT BETWEEN -90 AND 90 OR v_lng NOT BETWEEN -180 AND 180 THEN
        RAISE EXCEPTION 'Kho của Driver chưa có tọa độ hợp lệ để test bản đồ.';
    END IF;
    SELECT f.id INTO v_factory FROM factories f JOIN users u ON u.id = f.owner_id
    WHERE u.is_active AND u.role = 'FACTORY'
      AND f.latitude BETWEEN -90 AND 90 AND f.longitude BETWEEN -180 AND 180
      AND (chosen_factory_id IS NULL OR f.id = chosen_factory_id)
      AND (f.capacity_kg_per_month = 0 OR f.capacity_kg_per_month >= 450)
      AND 'PET' = ANY(string_to_array(replace(upper(f.accepted_materials), ' ', ''), ','))
      AND NOT EXISTS (SELECT 1 FROM factory_depot_partnerships p WHERE p.depot_id = v_depot AND p.factory_id = f.id
          AND (p.status = 'BLOCKED' OR p.blocked_by_depot OR p.blocked_by_factory))
    ORDER BY power(f.latitude - v_lat, 2) + power(f.longitude - v_lng, 2), f.id LIMIT 1;
    IF v_factory IS NULL THEN
        RAISE EXCEPTION 'Cần Factory hoạt động có tọa độ, nhận PET, không bị chặn; sức chứa chưa giới hạn hoặc >=450kg.';
    END IF;
    -- Cùng khóa depot với nghiệp vụ tạo/phân bổ lô; tránh seed đồng thời.
    PERFORM id FROM depots WHERE id = v_depot FOR UPDATE;
    FOR i IN 1..3 LOOP
        v_batch := ('d6100000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        v_job := ('d6200000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        v_notice := ('d6500000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        v_kg := 50 + i * 50;
        IF EXISTS (SELECT 1 FROM inventory_batches WHERE id = v_batch) THEN
            IF NOT EXISTS (SELECT 1 FROM inventory_batches WHERE id = v_batch AND depot_id = v_depot
                AND code = 'VC-PET-0' || i)
                OR NOT EXISTS (SELECT 1 FROM transport_jobs WHERE id = v_job AND batch_id = v_batch) THEN
                RAISE EXCEPTION 'Bộ demo % đã tồn tại nhưng không khớp hoặc thiếu chuyến. Không tự ghi đè.', i;
            END IF;
            CONTINUE;
        END IF;
        -- INSERT có chủ đích không ON CONFLICT: bộ dữ liệu dở dang phải rollback,
        -- không tái tạo lô trên nguồn hàng/chuyến cũ đã được sử dụng.
        INSERT INTO inventory_batches(id, code, depot_id, target_factory_id, material_type, declared_weight_kg, description, status,
            created_at, updated_at)
        VALUES(v_batch, 'VC-PET-0' || i, v_depot, v_factory, 'PET', v_kg,
            'Lô nhựa PET đóng bao số ' || i || ', hàng khô và đã phân loại, liên hệ kho trước khi nhận.', 'ACCEPTED',
            CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
        INSERT INTO transport_jobs(id, batch_id, status, created_at, updated_at)
        VALUES(v_job, v_batch, 'PENDING', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
        INSERT INTO notifications(id, user_id, title, message, is_read, created_at, transport_job_id)
        VALUES(v_notice, v_driver, 'Có chuyến giao hàng mới', 'Lô VC-PET-0' || i || ' đã sẵn sàng, vui lòng xác nhận lịch nhận hàng.',
            FALSE, CURRENT_TIMESTAMP, v_job);
    END LOOP;
END
$retrack_driver_pool_seed$;
-- RETRACK_DRIVER_POOL_SEED_END

-- RETRACK_DRIVER_LOCAL_SEED_BEGIN
DO $retrack_driver_local_seed$
DECLARE
    driver_email text := 'driver@retrack.vn';
    factory_demo_email text := 'factory.driver-local@retrack.test';
    v_lat numeric := 15.9874125;
    v_lng numeric := 108.256234375;
    v_address text := 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng';
    v_driver uuid; v_owner uuid; v_factory_source uuid;
    v_depot uuid := '00000000-0000-0000-0000-000000000010';
    v_factory uuid := 'd8200000-0000-4000-8000-000000000001';
    v_factory_user uuid := 'd8300000-0000-4000-8000-000000000001';
    v_staff uuid := 'd8400000-0000-4000-8000-000000000001';
    v_batch uuid; v_job uuid; v_notice uuid; i integer;
BEGIN
    IF current_setting('retrack.seed_demo', true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
    IF to_regclass('driver_delivery_events') IS NULL THEN
        RAISE EXCEPTION 'Thiếu schema driver_delivery_events từ db/bootstrap/retrack-system.sql.';
    END IF;
    -- Tuần tự hóa các lần chạy cùng fixture, không reset dữ liệu đã tồn tại.
    PERFORM pg_advisory_xact_lock(20261008, 64067);
    SELECT u.id, d.owner_id INTO v_driver, v_owner
    FROM users u JOIN depot_staffs s ON s.user_id = u.id
    JOIN depots d ON d.id = s.depot_id JOIN users owner_user ON owner_user.id = d.owner_id
    WHERE u.email = driver_email AND u.role = 'DRIVER' AND u.is_active
      AND s.staff_type = 'DRIVER' AND s.is_active
      AND owner_user.role = 'DEPOT_OWNER' AND owner_user.is_active
    ORDER BY s.id LIMIT 1;
    IF v_driver IS NULL THEN
        RAISE EXCEPTION 'Thiếu tài xế % và liên kết kho đang hoạt động. Sửa driver_email ở đầu file nếu dùng tài khoản khác.', driver_email;
    END IF;

    -- Đọc lại tọa độ đơn test tại chỗ nếu đã chạy seed Employee; không ghi vào pickup.
    SELECT COALESCE(p.latitude, v_lat), COALESCE(p.longitude, v_lng), COALESCE(p.address, v_address)
    INTO v_lat, v_lng, v_address FROM pickup_requests p
    WHERE p.id = 'e0000000-0929-4000-8000-000000000013';
    IF NOT FOUND THEN
        v_lat := 15.9874125; v_lng := 108.256234375;
        v_address := 'X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng';
    END IF;
    IF v_lat NOT BETWEEN -90 AND 90 OR v_lng NOT BETWEEN -180 AND 180 THEN
        RAISE EXCEPTION 'Tọa độ test Employee không hợp lệ.';
    END IF;

    -- Tài khoản Factory demo riêng để không làm dịch vụ Factory chọn nhầm giữa hai nhà máy.
    -- Sao chép hash đã có trong DB, không nhúng/in mật khẩu hoặc hash vào file/log.
    IF NOT EXISTS (SELECT 1 FROM users WHERE id = v_factory_user) THEN
        SELECT id INTO v_factory_source FROM users
        WHERE role = 'FACTORY' AND is_active AND password_hash <> ''
        ORDER BY (email = 'factory@retrack.vn') DESC, id LIMIT 1;
        IF v_factory_source IS NULL THEN RAISE EXCEPTION 'Cần một tài khoản Factory hoạt động để tạo tài khoản demo.'; END IF;
        INSERT INTO users(id, email, password_hash, role, full_name, phone, is_active, created_at, updated_at)
        SELECT v_factory_user, factory_demo_email, password_hash, 'FACTORY',
            'Nguyễn Thanh Hải', '', TRUE, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP
        FROM users WHERE id = v_factory_source;
        RAISE NOTICE 'Factory demo: %, dùng mật khẩu hiện tại của tài khoản nguồn % (chỉ sao chép khi tạo lần đầu).',
            factory_demo_email, (SELECT email FROM users WHERE id = v_factory_source);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM users WHERE id = v_factory_user AND email = factory_demo_email
        AND role = 'FACTORY' AND is_active AND full_name = 'Nguyễn Thanh Hải') THEN
        RAISE EXCEPTION 'UUID tài khoản demo đã tồn tại nhưng không khớp hoặc bị vô hiệu hóa; không ghi đè.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM depots WHERE id = v_depot) THEN
        INSERT INTO depots(id, owner_id, name, address, latitude, longitude, rating, verification_status, created_at)
        VALUES(v_depot, v_owner, 'Kho Thu Mua Hòa Hải',
            v_address, v_lat, v_lng, 0, 'APPROVED', CURRENT_TIMESTAMP);
    END IF;
    PERFORM id FROM depots WHERE id = v_depot FOR UPDATE;
    IF NOT EXISTS (SELECT 1 FROM depot_staffs WHERE id = v_staff) THEN
        INSERT INTO depot_staffs(id, depot_id, user_id, staff_type, is_active)
        VALUES(v_staff, v_depot, v_driver, 'DRIVER', TRUE);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM depot_staffs WHERE id = v_staff AND depot_id = v_depot
        AND user_id = v_driver AND staff_type = 'DRIVER' AND is_active) THEN
        RAISE EXCEPTION 'Liên kết tài xế fixture không khớp hoặc không hoạt động; không ghi đè.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM factories WHERE id = v_factory) THEN
        INSERT INTO factories(id, owner_id, name, address, latitude, longitude, rating,
            capacity_kg_per_month, minimum_purity_percent, accepted_materials, created_at, province_code)
        VALUES(v_factory, v_factory_user, 'Nhà máy Tái chế Hòa Hải',
            v_address, v_lat, v_lng, 0, 10000, 0, 'PET', CURRENT_TIMESTAMP, 48);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM factories WHERE id = v_factory AND owner_id = v_factory_user
        AND name = 'Nhà máy Tái chế Hòa Hải' AND address = v_address
        AND abs(latitude - v_lat) < 0.000001 AND abs(longitude - v_lng) < 0.000001) THEN
        RAISE EXCEPTION 'Nhà máy fixture không khớp chủ/tọa độ; không tự đổi dữ liệu cũ.';
    END IF;

    FOR i IN 1..3 LOOP
        v_batch := ('d8500000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        v_job := ('d8600000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        v_notice := ('d8700000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid;
        IF EXISTS (SELECT 1 FROM inventory_batches WHERE id = v_batch) THEN
            IF NOT EXISTS (SELECT 1 FROM inventory_batches WHERE id = v_batch AND depot_id = v_depot
                AND target_factory_id = v_factory AND code = 'VC-NHS-0' || i
                )
                OR NOT EXISTS (SELECT 1 FROM transport_jobs WHERE id = v_job AND batch_id = v_batch) THEN
                RAISE EXCEPTION 'Lô demo % tồn tại nhưng thiếu chuyến hoặc không khớp; không ghi đè.', i;
            END IF;
            CONTINUE;
        END IF;
        INSERT INTO inventory_batches(id, code, depot_id, target_factory_id, material_type,
            declared_weight_kg, description, status, image_urls, created_at, updated_at)
        VALUES(v_batch, 'VC-NHS-0' || i, v_depot, v_factory, 'PET', 50 + i * 50,
            'Hàng đã phân loại, đóng bao và sẵn sàng bàn giao theo lịch hẹn.',
            'TRANSPORT_READY', ARRAY[]::TEXT[], CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
        INSERT INTO transport_jobs(id, batch_id, status, created_at, updated_at)
        VALUES(v_job, v_batch, 'PENDING', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);
        INSERT INTO notifications(id, user_id, title, message, is_read, created_at, transport_job_id)
        VALUES(v_notice, v_driver, 'Lịch giao hàng tại Ngũ Hành Sơn',
            'VC-NHS-0' || i || ': hàng đã đóng bao, vui lòng xác nhận nhận chuyến và thời gian giao.',
            FALSE, CURRENT_TIMESTAMP, v_job);
    END LOOP;
    RAISE NOTICE 'Đã chuẩn bị 3 lô test tại chỗ. Không cần xóa 3 lô cũ; chuyến đã test không bị reset.';
END
$retrack_driver_local_seed$;
-- RETRACK_DRIVER_LOCAL_SEED_END

-- RETRACK_DRIVER_STOCK_SEED_BEGIN
-- Nguồn tồn demo khớp 450kg PET của mỗi bộ ba lô Driver; chưa khai giá vốn nên không báo lãi giả.
DO $retrack_driver_stock_seed$
BEGIN
IF current_setting('retrack.seed_demo', true) = 'on' THEN
INSERT INTO depot_stock_receipts
 (id,depot_id,created_by,source_type,reference,status,received_at,purchase_cost,costs_confirmed,request_hash,created_at,reviewed_at,reviewed_by)
SELECT v.id::uuid,d.id,d.owner_id,'OPENING_BALANCE',v.reference,'POSTED',NOW()-interval '3 days',0,FALSE,repeat('0',64),NOW(),NOW(),d.owner_id
FROM (VALUES
 ('d8800000-0000-4000-8000-000000000001','00000000-0000-0000-0000-000000000010','Chai PET chờ giao - nguồn nhập bổ sung'),
 ('d8800000-0000-4000-8000-000000000002','00000000-0000-0000-0000-000000000010','Chai PET tại khu tiếp nhận Ngũ Hành Sơn')
) AS v(id,depot_id,reference) JOIN depots d ON d.id=v.depot_id::uuid
ON CONFLICT(id) DO NOTHING;
INSERT INTO depot_stock_lines(id,receipt_id,kind,material_type,name,unit,quantity,reference_price,direct_cost,allocated_cost,condition_note,position)
SELECT v.id::uuid,r.id,'MATERIAL','PET','Nhựa PET','kg',450,0,0,NULL,'Chai nhựa PET sạch, lưu tại khu tiếp nhận.',0
FROM (VALUES
 ('d8900000-0000-4000-8000-000000000001','d8800000-0000-4000-8000-000000000001'),
 ('d8900000-0000-4000-8000-000000000002','d8800000-0000-4000-8000-000000000002')
) AS v(id,receipt_id) JOIN depot_stock_receipts r ON r.id=v.receipt_id::uuid
ON CONFLICT(id) DO NOTHING;
END IF;
END $retrack_driver_stock_seed$;
-- RETRACK_DRIVER_STOCK_SEED_END


-- RETRACK_FOUR_DEPOTS_SEED_BEGIN
-- Chỉ dùng khởi tạo DB mới; giữ ID lịch sử của hai kho để không mất liên kết tài xế/lô hàng.
DO $four_depots$
DECLARE d record; n int; m int; receipt uuid; existing numeric; reserved numeric; amount numeric; unit_cost numeric;
 materials text[] := ARRAY['IRON','PET','CARDBOARD','ALUMINUM','HDPE','PVC','PAPER','STEEL','COPPER','ELECTRONIC_WASTE'];
 material_names text[] := ARRAY['Sắt phân loại','Chai nhựa PET','Bìa carton','Nhôm sạch','Nhựa HDPE','Nhựa PVC','Giấy','Thép','Đồng','Phế liệu điện tử'];
 base_costs numeric[] := ARRAY[6000,8000,2500,28000,9000,4500,3000,7500,65000,12000];
 owner_two uuid := 'fb000000-0000-4000-8000-000000000001';
 names text[] := ARRAY['Hồ Quang Hưng','Đinh Văn Hòa','Lý Thành Trung','Mai Đức Long','Cao Văn Kiệt','Tạ Thị Ngân','Lâm Quốc Bảo','Vũ Minh Hiếu','Trịnh Tuấn Anh','Đoàn Thanh Trúc'];
 sellers text[] := ARRAY[
  'Đinh Thị Thanh','Mai Ngọc Tú','Lâm Thị Huệ','Cao Quốc Tuấn','Tạ Thị Dung','Lý Minh Châu','Đoàn Ngọc Linh','Trịnh Văn Khải','Vũ Thị Liên','Hồ Bảo Ngọc',
  'Đinh Quốc Việt','Mai Thanh Nga','Lâm Văn Thiện','Cao Thị Quỳnh','Tạ Minh Trí','Lý Thị Hồng','Đoàn Quốc An','Trịnh Thị Nhung','Vũ Thanh Hải','Hồ Thị Cẩm',
  'Đinh Hoàng Phúc','Mai Thị Thúy Hằng','Lâm Minh Tuấn','Cao Thị Ngọc Diệp','Tạ Quốc Hùng','Lý Thị Thanh Nhã','Đoàn Văn Lâm','Trịnh Thị Hồng Ánh','Vũ Hoàng Nam','Hồ Văn Minh',
  'Đinh Thị Mỹ Tiên','Mai Văn Khánh','Lâm Thị Phương Uyên','Cao Minh Đức','Tạ Thị Kim Xuyến','Lý Văn Hòa','Đoàn Thị Mai Anh','Trịnh Quốc Hưng','Vũ Thị Ngọc Bích','Hồ Thị Thảo Vy',
  'Phan Văn Hùng','Châu Thị Ngọc Trinh','Huỳnh Minh Sang','Trương Thị Thu Thủy','Tô Văn Khải','Chu Thị Bích Hằng','Lương Quốc Đạt','Hà Thị Mỹ Hạnh','Kiều Văn Tuấn','Nghiêm Thị Lan Phương',
  'Phan Thị Minh Thư','Châu Quốc Bảo','Huỳnh Thị Kim Ngân','Trương Hoàng Anh','Tô Thị Thanh Trúc','Chu Minh Hiếu','Lương Thị Hải Yến','Hà Văn Phong','Kiều Thị Thùy Dương','Nghiêm Đức Trọng'
 ];
BEGIN
 IF current_setting('retrack.seed_demo',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
 -- Tương thích bộ seed cũ đã có Depot 2, không tạo thêm Owner trùng email.
 SELECT id INTO owner_two FROM users WHERE email='giansde180117@fpt.edu.vn' AND role='DEPOT_OWNER'
  AND id IN ('fb000000-0000-4000-8000-000000000001','063ea15d-151f-5cac-9c09-58555d7e31f9');
 owner_two := coalesce(owner_two,'fb000000-0000-4000-8000-000000000001'::uuid);
 INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
 SELECT owner_two,'giansde180117@fpt.edu.vn',password_hash,'DEPOT_OWNER','Trần Quốc Bảo','0918456723',true,NOW(),NOW()
 FROM users WHERE email='giango9981@gmail.com' ON CONFLICT(id) DO NOTHING;
 UPDATE depots SET owner_id=owner_two,
 name=CASE WHEN id='00000000-0000-0000-0000-000000000010' THEN 'Kho Thu Mua An Phú' ELSE 'Kho Phế Liệu Hòa Bình' END,
 address=CASE WHEN id='00000000-0000-0000-0000-000000000010' THEN '120 Cách Mạng Tháng 8, phường Khuê Trung, quận Cẩm Lệ, Đà Nẵng' ELSE address END,
 latitude=CASE WHEN id='00000000-0000-0000-0000-000000000010' THEN 16.0265000 ELSE latitude END,
 longitude=CASE WHEN id='00000000-0000-0000-0000-000000000010' THEN 108.2115000 ELSE longitude END,
 description='Thu mua phế liệu phân loại, tiếp nhận và bốc xếp theo lịch.'
 WHERE id IN ('00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011');
 FOR n IN 11..20 LOOP
  INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
  SELECT ('fb200000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,'employee.dispatch'||n||'@retrack.test',
   password_hash,'DEPOT_EMPLOYEE',names[n-10],'090971'||lpad(n::text,4,'0'),true,NOW(),NOW()
  FROM users WHERE email='employee.dispatch01@retrack.test' ON CONFLICT(id) DO NOTHING;
  INSERT INTO depot_staffs(id,depot_id,user_id,staff_type,is_active)
  VALUES(('fb300000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,
   CASE WHEN n<=15 THEN '00000000-0000-0000-0000-000000000010'::uuid ELSE '00000000-0000-0000-0000-000000000011'::uuid END,
   ('fb200000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,'DEPOT_EMPLOYEE',true) ON CONFLICT(id) DO NOTHING;
 END LOOP;
 FOR n IN 21..80 LOOP
  INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
  SELECT ('fb400000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,'seller.dispatch'||n||'@retrack.test',
   password_hash,'SELLER',sellers[n-20],'090961'||lpad(n::text,4,'0'),true,NOW(),NOW()
  FROM users WHERE email='nguyenlanviet224@gmail.com' ON CONFLICT(id) DO NOTHING;
 END LOOP;
 INSERT INTO pickup_requests(id,seller_id,target_depot_id,description,address,latitude,longitude,
  collection_date,preferred_datetime,preferred_end_datetime,status,gross_amount,platform_fee_percentage,platform_fee_amount,net_amount,created_at,updated_at)
 SELECT replace(p.id::text,'fa500000','fb500000')::uuid,
  ('fb400000-0000-4000-8000-'||lpad((20+p.seq)::text,12,'0'))::uuid,
  CASE WHEN p.target_depot_id='fa100000-0000-4000-8000-000000000001' THEN '00000000-0000-0000-0000-000000000010'::uuid ELSE '00000000-0000-0000-0000-000000000011'::uuid END,
  CASE WHEN right(p.id::text,12)::int%2=0 THEN 'Cửa hàng có giấy bìa và vỏ chai đã đóng bao, nhờ gọi trước khi đến. '
   ELSE 'Gia đình dọn kho có sách và đồ kim loại để riêng, có người hỗ trợ cân. ' END
   ||'Liên hệ '||u.full_name||'. Đã để riêng tại '||p.address||'.',p.address,p.latitude,p.longitude,p.collection_date,p.preferred_datetime,p.preferred_end_datetime,
  'PENDING',0,5,0,0,NOW(),NOW()
 FROM (
  SELECT pr.*,row_number() OVER(ORDER BY pr.id)::int AS seq
  FROM pickup_requests pr
  WHERE pr.id BETWEEN 'fa500000-0000-4000-8000-000000000001' AND 'fa500000-0000-4000-8000-000000000160'
  AND ((right(pr.id::text,12)::int<=100 AND right(pr.id::text,12)::int%10 IN (5,7,9))
  OR (right(pr.id::text,12)::int>100 AND (right(pr.id::text,12)::int-101)%6 IN (0,2,4)))
 ) p JOIN users u ON u.id=('fb400000-0000-4000-8000-'||lpad((20+p.seq)::text,12,'0'))::uuid
 ON CONFLICT(id) DO NOTHING;
 -- Giữ nguyên tài xế sẵn có; chỉ bổ sung tài khoản riêng cho kho chưa có Driver hoạt động.
 FOR n IN 1..2 LOOP
  IF NOT EXISTS(SELECT 1 FROM depot_staffs st JOIN users u ON u.id=st.user_id
   WHERE st.depot_id=('fa100000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid
    AND st.staff_type='DRIVER' AND st.is_active AND u.role='DRIVER' AND u.is_active) THEN
   INSERT INTO users(id,email,password_hash,role,full_name,phone,is_active,created_at,updated_at)
   SELECT ('fc800000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,
    CASE WHEN n=1 THEN 'driver.thanhdat@retrack.test' ELSE 'driver.minhphat@retrack.test' END,
    password_hash,'DRIVER',CASE WHEN n=1 THEN 'Nguyễn Tiến Dũng' ELSE 'Lê Văn Cường' END,
    '090972000'||n,true,NOW(),NOW() FROM users WHERE email='driver@retrack.vn' ON CONFLICT(id) DO NOTHING;
   INSERT INTO depot_staffs(id,depot_id,user_id,staff_type,is_active)
   VALUES(('fc900000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,
    ('fa100000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,
    ('fc800000-0000-4000-8000-'||lpad(n::text,12,'0'))::uuid,'DRIVER',true) ON CONFLICT(id) DO NOTHING;
  END IF;
 END LOOP;
 FOR d IN SELECT *,row_number() OVER(ORDER BY id)::int AS pos FROM depots
  WHERE id IN ('00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
               'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002') LOOP
  UPDATE depots SET contact_phone=coalesce(contact_phone,'090832450'||d.pos),tax_code=coalesce(tax_code,'040218730'||d.pos),description=coalesce(description,'Thu mua giấy, nhựa và kim loại; tiếp nhận hàng tại '||d.name||'.') WHERE id=d.id;
  INSERT INTO depot_verification_submissions(id,depot_id,status,note,depot_name,depot_address,tax_code,submitted_at,reviewed_at,reviewed_by,review_reason)
  VALUES(('fc100000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,d.id,'APPROVED','Hồ sơ đăng ký hoạt động thu mua và địa điểm tiếp nhận hàng.',
   d.name,d.address,'040218730'||d.pos,NOW()-interval '2 days',NOW()-interval '1 day','00000000-0000-0000-0000-000000000001','Đã đối chiếu thông tin đăng ký và địa điểm kho.') ON CONFLICT(id) DO NOTHING;
  INSERT INTO depot_subscriptions(depot_id,paid_until)
  VALUES(d.id,((CURRENT_TIMESTAMP AT TIME ZONE 'Asia/Ho_Chi_Minh')+interval '1 month') AT TIME ZONE 'Asia/Ho_Chi_Minh') ON CONFLICT(depot_id) DO NOTHING;
  INSERT INTO depot_subscription_orders(id,depot_id,payer_id,amount,status,order_code,created_at,paid_at,period_start,period_end,approved_by,review_note)
  SELECT ('fc200000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,d.id,d.owner_id,199000,'PAID',8800000000000000+d.pos,
   NOW(),NOW(),NOW(),paid_until,'00000000-0000-0000-0000-000000000001','Đã xác nhận phí dịch vụ quản lý kho một tháng.'
  FROM depot_subscriptions WHERE depot_id=d.id ON CONFLICT(id) DO NOTHING;

  INSERT INTO inventory_batches(id,code,depot_id,material_type,declared_weight_kg,description,status,image_urls,created_at,updated_at)
  VALUES(('fc500000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,'LO-XUAT-'||d.pos,d.id,'IRON',100+d.pos*25,
   'Sắt đã phân loại và đóng bó, chờ đối tác xác nhận lịch nhận hàng.','MARKETPLACE',ARRAY[]::text[],NOW(),NOW()) ON CONFLICT(id) DO NOTHING;
  INSERT INTO inventory_batches(id,code,depot_id,target_factory_id,material_type,declared_weight_kg,description,status,image_urls,created_at,updated_at,agreed_price_per_kg,gross_amount,platform_fee_amount,net_amount,settled_at,factory_received_at)
  VALUES(('fc600000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,'LO-QT-'||d.pos,d.id,'00000000-0000-0000-0000-000000000020','PET',100+d.pos*10,
   'Chai PET đóng kiện, đã cân và thống nhất giá sau kiểm tra chất lượng.','COMPLETED',ARRAY[]::text[],NOW()-interval '1 day',NOW(),10000,(100+d.pos*10)*10000,(100+d.pos*10)*500,(100+d.pos*10)*9500,NOW()-interval '6 hours',NOW()-interval '8 hours') ON CONFLICT(id) DO NOTHING;
  INSERT INTO batch_quality_checks(id,batch_id,factory_id,actual_weight_kg,grade,agreed_price_per_kg,gross_amount,platform_fee_percentage,platform_fee_amount,net_amount,is_accepted,created_at)
  VALUES(('fc700000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,('fc600000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid,
   '00000000-0000-0000-0000-000000000020',100+d.pos*10,'A',10000,(100+d.pos*10)*10000,5,(100+d.pos*10)*500,(100+d.pos*10)*9500,true,NOW()) ON CONFLICT(id) DO NOTHING;
  -- Lịch sử đánh giá cho hai kho mới, có dòng cân và tiền đã trả; chỉ thêm UUID demo cố định.
  IF d.pos>2 THEN
   FOR n IN 1..2 LOOP
    INSERT INTO pickup_requests(id,seller_id,target_depot_id,accepted_collector_id,description,address,latitude,longitude,
     status,gross_amount,net_amount,payment_method,payment_reference,stock_received_at,created_at,updated_at)
    VALUES(('fd100000-0000-4000-8000-'||lpad((d.pos*10+n)::text,12,'0'))::uuid,
     CASE WHEN n=1 THEN '00000000-0000-0000-0000-000000000002'::uuid ELSE '00000000-0000-0000-0000-000000000009'::uuid END,d.id,
     (SELECT st.user_id FROM depot_staffs st JOIN users u ON u.id=st.user_id WHERE st.depot_id=d.id AND st.staff_type='DEPOT_EMPLOYEE' AND st.is_active AND u.is_active ORDER BY st.id LIMIT 1),
     'Đã thu gom, cân, bàn giao và thanh toán đầy đủ theo thỏa thuận.',d.address,d.latitude,d.longitude,
     'DONE',6000,6000,'CASH','TM-'||d.pos||'-'||n,NOW()-interval '4 days',NOW()-interval '5 days',NOW()-interval '4 days')
    ON CONFLICT(id) DO NOTHING;
    INSERT INTO pickup_request_items(id,pickup_request_id,material_type,weight_kg,price_per_kg,sub_total)
    VALUES(('fd200000-0000-4000-8000-'||lpad((d.pos*10+n)::text,12,'0'))::uuid,
     ('fd100000-0000-4000-8000-'||lpad((d.pos*10+n)::text,12,'0'))::uuid,'IRON',1,6000,6000) ON CONFLICT(id) DO NOTHING;
   END LOOP;
  END IF;
  receipt:=('fc300000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::uuid;
  IF NOT EXISTS(SELECT 1 FROM depot_stock_receipts WHERE id=receipt) THEN
   INSERT INTO depot_stock_receipts(id,depot_id,created_by,source_type,reference,status,received_at,purchase_cost,costs_confirmed,request_hash,posted_at,posted_by)
   VALUES(receipt,d.id,d.owner_id,'OPENING_BALANCE','Kiểm kê hàng phân loại đầu kỳ','POSTED',NOW()-interval '1 day',0,true,repeat('0',64),NOW(),d.owner_id);
   FOR m IN 1..array_length(materials,1) LOOP
    SELECT coalesce(sum(weight_kg),0) INTO existing FROM pickup_request_items i JOIN pickup_requests p ON p.id=i.pickup_request_id
     WHERE p.target_depot_id=d.id AND p.status='DONE' AND i.material_type=materials[m];
    SELECT existing+coalesce(sum(l.quantity),0) INTO existing FROM depot_stock_lines l JOIN depot_stock_receipts r ON r.id=l.receipt_id
     WHERE r.depot_id=d.id AND r.status='POSTED' AND l.kind='MATERIAL' AND l.material_type=materials[m];
    SELECT coalesce(sum(declared_weight_kg),0) INTO reserved FROM inventory_batches WHERE depot_id=d.id AND status NOT IN ('CANCELLED','RETURNED')
     AND material_type=materials[m];
    -- Bù lượng đang giữ/đã xuất: tồn khả dụng khởi tạo đúng 1.000 kg mỗi mã.
    amount:=greatest(0,1000+reserved-existing);
    unit_cost:=round(base_costs[m]*(1+(d.pos-1)*0.03),0);
    IF amount>0 THEN
    -- Hai dòng cùng vật liệu, khác vốn; mã dòng ổn định để kiểm tra FIFO.
    INSERT INTO depot_stock_lines(id,receipt_id,kind,material_type,name,unit,quantity,reference_price,direct_cost,allocated_cost,condition_note,position)
    SELECT (v.prefix||'-0000-4000-8000-'||lpad((d.pos*100+m)::text,12,'0'))::uuid,receipt,'MATERIAL',
     materials[m],material_names[m],'kg',v.qty,unit_cost+v.extra_cost,0,v.qty*(unit_cost+v.extra_cost),
     'Tồn kho đầu kỳ đã phân loại, định giá theo đợt nhập kho.',m*2+v.position
    FROM (VALUES ('fc400000',round(amount*0.6,3),0::numeric,0),
                 ('fd500000',amount-round(amount*0.6,3),round(unit_cost*0.05,0),1)) v(prefix,qty,extra_cost,position)
    WHERE v.qty>0;
    END IF;
   END LOOP;
   UPDATE depot_stock_receipts SET purchase_cost=(SELECT sum(allocated_cost) FROM depot_stock_lines l WHERE l.receipt_id=depot_stock_receipts.id) WHERE id=receipt;
  END IF;
 END LOOP;
 -- Hai kho đầu giữ review có sẵn; mỗi kho mới có hai review cho hai đơn đã hoàn tất.
 FOR d IN SELECT id FROM depots WHERE id IN ('fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002') LOOP
  INSERT INTO seller_depot_reviews(id,pickup_request_id,depot_id,rating,comment,created_at)
  SELECT md5('depot-review-demo-'||p.id::text)::uuid,p.id,d.id,
   CASE WHEN p.pos=2 THEN 5 WHEN d.id='fa100000-0000-4000-8000-000000000001' THEN 4 ELSE 3 END,
   CASE WHEN p.pos=2 THEN 'Cân rõ ràng, thanh toán đủ.' ELSE 'Đã thu gom và thanh toán theo thỏa thuận.' END,NOW()-interval '1 day'
  FROM (SELECT id,row_number() OVER(ORDER BY id) AS pos FROM pickup_requests WHERE target_depot_id=d.id AND status='DONE' ORDER BY id LIMIT 2) p
  ON CONFLICT(id) DO NOTHING;
 END LOOP;
 UPDATE depots seeded_depot SET rating=(SELECT round(avg(r.rating),2) FROM seller_depot_reviews r WHERE r.depot_id=seeded_depot.id)
 WHERE seeded_depot.id IN ('00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
 'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002');
END $four_depots$;
-- RETRACK_FOUR_DEPOTS_SEED_END

-- Giá thu mua riêng từng kho; không ghi đè bảng giá người dùng đã sửa.
DO $buying_prices_demo$
BEGIN
    IF current_setting('retrack.seed_demo', true) = 'on' THEN
        INSERT INTO depot_buying_prices(depot_id, material_type, price_per_kg, condition_note)
        SELECT d.id, p.material, round(p.price*(1+(d.pos-1)*0.04),0), p.condition_note
        FROM (SELECT id,row_number() OVER(ORDER BY id)::int AS pos FROM depots
          WHERE id IN ('00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
            'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002')) d
        CROSS JOIN (VALUES
          ('IRON',6500,'Sắt vụn, sắt công trình đã tách tạp chất, không lẫn đất cát.'),
          ('PET',8500,'Chai nhựa PET sạch, đã đổ rỗng và phân loại riêng.'),
          ('CARDBOARD',2800,'Bìa carton khô ráo, sạch sẽ, ép gọn hoặc buộc thành bó.'),
          ('ALUMINUM',30000,'Nhôm lon, nhôm thanh sạch, không lẫn sắt thép và tạp chất.'),
          ('HDPE',9500,'Can, chai nhựa HDPE khô sạch, không chứa hóa chất độc hại.'),
          ('PVC',5000,'Ống nhựa, phế liệu PVC sạch, không cháy sém hoặc lẫn nhựa khác.'),
          ('PAPER',3200,'Giấy báo, giấy văn phòng khô ráo, không ẩm mốc hay dính dầu mỡ.'),
          ('STEEL',8000,'Thép phế liệu, thép tấm hoặc thanh đã phân loại sạch.'),
          ('COPPER',70000,'Đồng dây, đồng đỏ hoặc đồng vàng đã bóc vỏ và phân loại rõ.'),
          ('ELECTRONIC_WASTE',13000,'Bo mạch, linh kiện điện tử cũ còn nguyên cụm, chưa đốt phá.')
        ) p(material,price,condition_note)
        ON CONFLICT (depot_id, material_type) DO NOTHING;
    END IF;
END $buying_prices_demo$;

-- RETRACK_PET_FIFO_DEMO_BEGIN
-- DB demo đang có dữ liệu: sao lưu, dừng app/worker, chọn CHỈ khối BEGIN/END marker này.
-- Một DO là một giao dịch nguyên tử cho cả 4 kho. Không cần chạy lại bootstrap/seed khác.
-- Chỉ đổi phần còn khả dụng của nguồn PET seed đã biết; không reset lô, tiền hoặc lịch sử.
-- Nếu tồn đã thay đổi/nguồn đã có snapshot hoặc điều chỉnh: dừng, không tự ép lại 1 tấn.
DO $pet_fifo_demo$
DECLARE
    d RECORD; s RECORD; n INTEGER; present INTEGER; active_quantity NUMERIC; free_quantity NUMERIC;
    receipt UUID; line UUID; old_receipt UUID; old_lines UUID[]; receipt_ids UUID[]; line_ids UUID[];
    prices NUMERIC[] := ARRAY[6000,7000,8000,9000,10000,11000,8500];
    qty NUMERIC; price NUMERIC; first_date TIMESTAMPTZ;
BEGIN
    IF current_setting('retrack.seed_demo',true) = 'off' THEN RETURN; END IF;
    IF (SELECT count(*) FROM depots WHERE id IN (
        '00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
        'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002')) <> 4 THEN
        RAISE EXCEPTION 'Seed FIFO PET cần đủ 4 kho demo gốc. Không thay đổi dữ liệu.';
    END IF;
    -- Cùng thứ tự khóa depot như nghiệp vụ giữ/xuất/hủy tồn; vẫn dừng app khi nâng DB.
    PERFORM id FROM depots WHERE id IN (
        '00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
        'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002') ORDER BY id FOR UPDATE;
    FOR d IN SELECT *,row_number() OVER(ORDER BY id)::int AS pos FROM depots WHERE id IN (
        '00000000-0000-0000-0000-000000000010','00000000-0000-0000-0000-000000000011',
        'fa100000-0000-4000-8000-000000000001','fa100000-0000-4000-8000-000000000002') ORDER BY id LOOP
        receipt_ids := ARRAY[]::UUID[]; line_ids := ARRAY[]::UUID[];
        FOR n IN 1..7 LOOP
            receipt_ids := array_append(receipt_ids,md5('retrack-pet-fifo-v1-receipt-'||d.id||'-'||n)::UUID);
            line_ids := array_append(line_ids,md5('retrack-pet-fifo-v1-line-'||d.id||'-'||n)::UUID);
        END LOOP;
        SELECT count(*) INTO present FROM depot_stock_receipts WHERE id=ANY(receipt_ids);
        IF present > 0 OR EXISTS(SELECT 1 FROM depot_stock_lines WHERE id=ANY(line_ids)) THEN
            IF present <> 7 OR (SELECT count(*) FROM depot_stock_lines l JOIN depot_stock_receipts r ON r.id=l.receipt_id
                WHERE l.id=ANY(line_ids) AND r.id=ANY(receipt_ids) AND r.depot_id=d.id
                    AND r.reference LIKE 'Nhập chai PET - Đợt %' AND l.material_type='PET' AND l.kind='MATERIAL') <> 7 THEN
                RAISE EXCEPTION 'Kho %: bộ FIFO PET tồn tại một phần/không khớp. Không ghi đè.',d.name;
            END IF;
            RAISE NOTICE 'Kho %: đã có 7 đợt FIFO PET; giữ nguyên hàng đã dùng, không bù lại tồn.',d.name;
            CONTINUE;
        END IF;
        old_receipt := ('fc300000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::UUID;
        old_lines := ARRAY[
            ('fc400000-0000-4000-8000-'||lpad((d.pos*100+2)::text,12,'0'))::UUID,
            ('fd500000-0000-4000-8000-'||lpad((d.pos*100+2)::text,12,'0'))::UUID];
        IF d.pos=1 THEN
            old_lines := old_lines || ARRAY['d8900000-0000-4000-8000-000000000001'::UUID,
                'd8900000-0000-4000-8000-000000000002'::UUID];
        END IF;
        IF NOT EXISTS(SELECT 1 FROM depot_stock_receipts WHERE id=old_receipt AND depot_id=d.id
            AND source_type='OPENING_BALANCE' AND status='POSTED' AND reference='Kiểm kê hàng phân loại đầu kỳ')
            OR EXISTS(SELECT 1 FROM depot_batch_cost_sources WHERE source_type='RECEIPT' AND source_id=ANY(old_lines))
            OR EXISTS(SELECT 1 FROM depot_stock_cost_adjustments WHERE line_id=ANY(old_lines))
            OR EXISTS(SELECT 1 FROM depot_stock_expenses e JOIN depot_stock_lines l ON l.receipt_id=e.receipt_id WHERE l.id=ANY(old_lines)) THEN
            RAISE EXCEPTION 'Kho %: nguồn PET gốc không còn nguyên trạng hoặc đã có snapshot/điều chỉnh/chi phí. Không sửa lịch sử.',d.name;
        END IF;
        SELECT coalesce(sum(b.declared_weight_kg),0) INTO active_quantity FROM inventory_batches b
        WHERE b.depot_id=d.id AND b.material_type IN ('PET','Nhựa PET') AND b.status NOT IN ('CANCELLED','RETURNED')
            AND (b.status<>'REJECTED' OR b.factory_received_at IS NOT NULL
                OR EXISTS(SELECT 1 FROM batch_quality_checks q WHERE q.batch_id=b.id)
                OR EXISTS(SELECT 1 FROM transport_jobs t WHERE t.batch_id=b.id AND t.status IN ('PICKED_UP','DELIVERED')));
        SELECT coalesce(sum(x.quantity),0)-active_quantity INTO free_quantity FROM (
            SELECT i.weight_kg quantity FROM pickup_request_items i JOIN pickup_requests p ON p.id=i.pickup_request_id
                WHERE p.target_depot_id=d.id AND p.status='DONE' AND i.material_type IN ('PET','Nhựa PET')
            UNION ALL SELECT l.quantity FROM depot_stock_lines l JOIN depot_stock_receipts r ON r.id=l.receipt_id
                WHERE r.depot_id=d.id AND r.status='POSTED' AND l.kind='MATERIAL' AND l.material_type IN ('PET','Nhựa PET')
        ) x;
        IF free_quantity <> 1000 THEN
            RAISE EXCEPTION 'Kho %: PET khả dụng là % kg, khác 1.000 kg của seed gốc. Không bơm thêm hay xóa hàng.',d.name,free_quantity;
        END IF;
        -- Chỉ thay nguồn demo chưa có snapshot. Lô cũ chưa truy nguồn vẫn chiếm đủ tổng lượng;
        -- không sửa bất kỳ đơn Seller, lô xuất hay giá đã chốt nào.
        IF EXISTS(SELECT 1 FROM inventory_batches b WHERE b.depot_id=d.id AND b.material_type IN ('PET','Nhựa PET')
            AND b.id NOT IN ('00000000-0000-0000-0000-000000001101','00000000-0000-0000-0000-000000001111',
                '00000000-0000-0000-0000-000000001114')
            AND b.id::text NOT LIKE 'd6100000-0000-4000-8000-%'
            AND b.id::text NOT LIKE 'd8500000-0000-4000-8000-%'
            AND b.id <> ('fc600000-0000-4000-8000-'||lpad(d.pos::text,12,'0'))::UUID) THEN
            RAISE EXCEPTION 'Kho %: có lô PET ngoài bộ demo. Cần đối soát, không tự đổi tồn.',d.name;
        END IF;
        FOR s IN SELECT l.*,r.depot_id,r.status receipt_status,r.source_type,r.request_hash
            FROM depot_stock_lines l JOIN depot_stock_receipts r ON r.id=l.receipt_id WHERE l.id=ANY(old_lines)
            ORDER BY array_position(old_lines,l.id)
        LOOP
            IF s.depot_id<>d.id OR s.receipt_status<>'POSTED' OR s.source_type<>'OPENING_BALANCE'
                OR s.request_hash<>repeat('0',64) OR s.kind<>'MATERIAL' OR s.material_type<>'PET'
                OR s.unit<>'kg' OR s.direct_cost<>0 OR s.agreement_item_id IS NOT NULL THEN
                RAISE EXCEPTION 'Kho %: nguồn demo PET đã đổi nội dung. Không ghi đè.',d.name;
            END IF;
            IF (s.receipt_id=old_receipt AND (s.allocated_cost IS NULL OR
                s.allocated_cost/s.quantity <> round(8000*(1+(d.pos-1)*0.03),0)
                    + CASE WHEN array_position(old_lines,s.id)=2 THEN round(round(8000*(1+(d.pos-1)*0.03),0)*0.05,0) ELSE 0 END))
                OR (s.receipt_id<>old_receipt AND (s.quantity<>450 OR s.allocated_cost IS NOT NULL OR s.reference_price<>0)) THEN
                RAISE EXCEPTION 'Kho %: vốn hoặc nguồn Driver demo đã đổi. Không ghi đè.',d.name;
            END IF;
            qty := least(s.quantity,free_quantity);
            IF qty<=0 THEN CONTINUE; END IF;
            IF qty=s.quantity THEN
                IF s.receipt_id<>old_receipt THEN
                    RAISE EXCEPTION 'Kho %: nguồn Driver không còn lượng giữ cho lô demo. Cần đối soát.',d.name;
                END IF;
                DELETE FROM depot_stock_lines WHERE id=s.id;
            ELSE
                UPDATE depot_stock_lines SET allocated_cost=round(allocated_cost*(quantity-qty)/quantity,0),
                    quantity=quantity-qty WHERE id=s.id;
            END IF;
            free_quantity := free_quantity-qty;
        END LOOP;
        IF free_quantity<>0 THEN
            RAISE EXCEPTION 'Kho %: không đủ nguồn tồn đầu kỳ demo để tách PET, không sửa nguồn thực.',d.name;
        END IF;
        UPDATE depot_stock_receipts r SET purchase_cost=(SELECT coalesce(sum(l.allocated_cost),0) FROM depot_stock_lines l WHERE l.receipt_id=r.id)
            WHERE r.id=old_receipt;
        SELECT greatest(NOW(),coalesce(max(received_at),NOW())) INTO first_date FROM (
            SELECT received_at FROM depot_stock_receipts WHERE depot_id=d.id AND status='POSTED'
            UNION ALL SELECT coalesce(stock_received_at,updated_at) FROM pickup_requests WHERE target_depot_id=d.id AND status='DONE'
        ) x;
        FOR n IN 1..7 LOOP
            receipt := receipt_ids[n]; line := line_ids[n]; qty := CASE WHEN n<=6 THEN 50 ELSE 700 END;
            price := prices[n]+(d.pos-1)*200;
            INSERT INTO depot_stock_receipts(id,depot_id,created_by,source_type,reference,status,received_at,
                purchase_cost,costs_confirmed,request_hash,posted_at,posted_by)
            VALUES(receipt,d.id,d.owner_id,'OPENING_BALANCE','Nhập chai PET - Đợt '||lpad(n::text,2,'0'),
                'POSTED',first_date+n*interval '1 second',qty*price,true,repeat('0',64),NOW(),d.owner_id);
            INSERT INTO depot_stock_lines(id,receipt_id,kind,material_type,name,unit,quantity,reference_price,direct_cost,allocated_cost,condition_note,position)
            VALUES(line,receipt,'MATERIAL','PET','Nhựa PET','kg',qty,price,0,qty*price,
                'Chai PET đã phân loại, đóng bao; giá vốn gồm tiền mua và chi phí trực tiếp đã ghi.',0);
        END LOOP;
        RAISE NOTICE 'Kho %: PET khả dụng 1.000 kg = 6 đợt x 50 kg + 700 kg; vốn đợt đầu % đ/kg.',d.name,prices[1]+(d.pos-1)*200;
    END LOOP;
END $pet_fifo_demo$;
-- RETRACK_PET_FIFO_DEMO_END
-- RETRACK_FACTORY_PROFILE_BANK_SEED_BEGIN
-- Dữ liệu khởi tạo kiểm thử: không phải hồ sơ pháp lý hoặc xác minh ngân hàng thực tế.
-- DB đang có dữ liệu: sao lưu, chạy riêng khối này với SET LOCAL retrack.seed_demo='on'.
DO $factory_bank_seed$
DECLARE
    seed_admin UUID := '00000000-0000-0000-0000-000000000001';
    seed_owner UUID := '00000000-0000-0000-0000-000000000003';
    item RECORD; approval UUID; previous JSONB; materials TEXT; applied_at TIMESTAMPTZ := NOW();
BEGIN
    IF current_setting('retrack.seed_demo',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
    PERFORM id FROM users WHERE id IN (seed_admin,seed_owner,
        '00000000-0000-0000-0000-000000000006','00000000-0000-0000-0000-000000000007',
        '00000000-0000-0000-0000-000000000008','d8300000-0000-4000-8000-000000000001') ORDER BY id FOR UPDATE;
    IF NOT EXISTS(SELECT 1 FROM users WHERE id=seed_admin AND email='admin@retrack.vn' AND role='ADMIN')
        OR NOT EXISTS(SELECT 1 FROM users WHERE id=seed_owner AND email='giango9981@gmail.com' AND role='DEPOT_OWNER') THEN
        RAISE EXCEPTION 'Không khớp tài khoản Admin/Depot seed; không tự đổi hồ sơ của tài khoản khác.';
    END IF;
    IF NOT EXISTS(SELECT 1 FROM users WHERE id=seed_admin AND is_active) THEN RETURN; END IF;

    FOR item IN SELECT * FROM (VALUES
        ('00000000-0000-0000-0000-000000000020'::uuid,'00000000-0000-0000-0000-000000000006'::uuid,'factory@retrack.vn','PET,HDPE,PVC'),
        ('00000000-0000-0000-0000-000000000021'::uuid,'00000000-0000-0000-0000-000000000007'::uuid,'factory2@retrack.vn','ALUMINUM,IRON,STEEL,COPPER'),
        ('00000000-0000-0000-0000-000000000022'::uuid,'00000000-0000-0000-0000-000000000008'::uuid,'factory3@retrack.vn','PAPER,CARDBOARD'),
        ('d8200000-0000-4000-8000-000000000001'::uuid,'d8300000-0000-4000-8000-000000000001'::uuid,'factory.driver-local@retrack.test','PET,HDPE,PVC,IRON,ALUMINUM,COPPER,ELECTRONIC_WASTE')
    ) v(factory_id,owner_id,email,accepted) LOOP
        -- DB cũ có thể chưa nạp bộ tài xế tại chỗ; không tạo thêm tài khoản/chuyến chỉ để bổ sung hồ sơ.
        IF item.email='factory.driver-local@retrack.test'
            AND NOT EXISTS(SELECT 1 FROM factories WHERE id=item.factory_id)
            AND NOT EXISTS(SELECT 1 FROM users WHERE id=item.owner_id) THEN CONTINUE; END IF;
        PERFORM id FROM factories WHERE id=item.factory_id FOR UPDATE;
        IF NOT EXISTS(SELECT 1 FROM factories f JOIN users u ON u.id=f.owner_id
            WHERE f.id=item.factory_id AND f.owner_id=item.owner_id AND u.email=item.email AND u.role='FACTORY') THEN
            RAISE EXCEPTION 'Hồ sơ Factory seed % không khớp chủ tài khoản; không ghi đè.',item.factory_id;
        END IF;
        IF NOT EXISTS(SELECT 1 FROM users WHERE id=item.owner_id AND is_active) THEN CONTINUE; END IF;
        approval := md5('retrack-factory-profile-approved-v1-'||item.factory_id)::uuid;
        IF EXISTS(SELECT 1 FROM audit_logs WHERE id=approval) THEN
            IF NOT EXISTS(SELECT 1 FROM audit_logs WHERE id=approval AND user_id=seed_admin
                AND action='REVIEW_FACTORY_VERIFICATION' AND entity_name='Factory' AND entity_id=item.factory_id
                AND new_data::jsonb->>'Source'='SEED_FACTORY_BANK_V1') THEN
                RAISE EXCEPTION 'Mã lịch sử Factory seed đã được dùng cho dữ liệu khác.';
            END IF;
            CONTINUE;
        END IF;
        SELECT jsonb_build_object('Status',verification_status,'AcceptedMaterials',accepted_materials)
            INTO previous FROM factories WHERE id=item.factory_id;
        SELECT string_agg(code,',' ORDER BY code) INTO materials FROM (
            SELECT DISTINCT upper(trim(value)) AS code FROM factories f,
                unnest(string_to_array(f.accepted_materials||','||item.accepted,',')) value
            WHERE f.id=item.factory_id AND trim(value)<>''
        ) codes;
        UPDATE factories SET accepted_materials=materials,verification_status='APPROVED',
            verification_submitted_at=coalesce(verification_submitted_at,applied_at),
            verification_reviewed_at=applied_at,verification_reviewed_by=seed_admin,verification_reason=NULL,
            capacity_kg_per_month=greatest(capacity_kg_per_month,20000),province_code=coalesce(province_code,48)
        WHERE id=item.factory_id;
        INSERT INTO audit_logs(id,user_id,action,entity_name,entity_id,old_data,new_data,created_at)
        VALUES(approval,seed_admin,'REVIEW_FACTORY_VERIFICATION','Factory',item.factory_id,previous::text,
            jsonb_build_object('Status','APPROVED','Reason',NULL,'Source','SEED_FACTORY_BANK_V1')::text,applied_at);
    END LOOP;

    approval := md5('retrack-depot-ngo-sy-gia-mb-bank-v1')::uuid;
    IF EXISTS(SELECT 1 FROM audit_logs WHERE id=approval) THEN
        IF NOT EXISTS(SELECT 1 FROM audit_logs WHERE id=approval AND user_id=seed_admin AND action='OWNER_BANK_VERIFIED'
            AND entity_name='users' AND entity_id=seed_owner AND new_data::jsonb->>'source'='SEED_FACTORY_BANK_V1') THEN
            RAISE EXCEPTION 'Mã lịch sử ngân hàng seed đã được dùng cho dữ liệu khác.';
        END IF;
    ELSIF EXISTS(SELECT 1 FROM users WHERE id=seed_owner AND is_active) THEN
        SELECT jsonb_build_object('status',bank_status) INTO previous FROM users WHERE id=seed_owner;
        UPDATE users SET bank_name='MB Bank',bank_bin='970422',bank_account_number='9011010199999',
            bank_account_name='NGO SY GIA',bank_status='VERIFIED',bank_verified_at=applied_at,
            bank_changed_at=applied_at,bank_reject_reason=NULL,bank_qr_url=NULL WHERE id=seed_owner;
        INSERT INTO audit_logs(id,user_id,action,entity_name,entity_id,old_data,new_data,created_at)
        VALUES(approval,seed_admin,'OWNER_BANK_VERIFIED','users',seed_owner,previous::text,
            jsonb_build_object('bin','970422','account','*********9999','source','SEED_FACTORY_BANK_V1')::text,applied_at);
    END IF;

    -- Nhu cầu mới có UUID cố định, chạy lại không mở lại đơn đã đóng hoặc đổi giá/hạn đã chỉnh.
    INSERT INTO factory_demands(id,factory_id,material_type,required_weight_kg,min_price_per_kg,max_price_per_kg,
        deadline,is_active,note,created_at,updated_at)
    SELECT md5('retrack-factory-multi-material-v1-'||v.factory_id||'-'||v.material)::uuid,
        v.factory_id::uuid,v.material,v.kg,v.min_price,v.max_price,applied_at+INTERVAL '30 days',TRUE,v.note,applied_at,applied_at
    FROM (VALUES
        ('00000000-0000-0000-0000-000000000020','PVC',2000,4000,7000,'Thu mua nhựa PVC đã phân loại, sạch và khô, không lẫn kim loại.'),
        ('00000000-0000-0000-0000-000000000021','IRON',5000,7000,11000,'Thu mua sắt phế liệu đã phân loại, hạn chế đất cát và phụ kiện phi kim.'),
        ('00000000-0000-0000-0000-000000000021','STEEL',3000,8000,12000,'Thu mua thép phế liệu đã cắt gọn, thống nhất quy cách trước khi giao.'),
        ('d8200000-0000-4000-8000-000000000001','PET',2500,7000,10000,'Thu mua chai PET khô, đóng bao hoặc ép kiện, không lẫn rác sinh hoạt.'),
        ('d8200000-0000-4000-8000-000000000001','HDPE',2000,9000,14000,'Thu mua can và chai HDPE đã làm sạch và tách vật liệu khác.'),
        ('d8200000-0000-4000-8000-000000000001','IRON',4000,7000,10000,'Thu mua sắt phế liệu đã phân loại, cân đối chiếu khi nhận hàng.'),
        ('d8200000-0000-4000-8000-000000000001','ALUMINUM',2000,22000,30000,'Thu mua nhôm sạch, đã loại bỏ ốc vít sắt và chi tiết nhựa.'),
        ('d8200000-0000-4000-8000-000000000001','COPPER',1000,65000,85000,'Thu mua đồng đã tách vỏ và phân loại, giá chốt sau kiểm tra chất lượng.'),
        ('d8200000-0000-4000-8000-000000000001','ELECTRONIC_WASTE',1500,10000,18000,'Tiếp nhận phế liệu điện tử đã phân loại; thống nhất yêu cầu tiếp nhận trước khi vận chuyển.')
    ) v(factory_id,material,kg,min_price,max_price,note)
    JOIN factories f ON f.id=v.factory_id::uuid JOIN users u ON u.id=f.owner_id
    WHERE u.is_active AND f.verification_status='APPROVED'
        AND v.material=ANY(string_to_array(f.accepted_materials,','))
    ON CONFLICT(id) DO NOTHING;
END $factory_bank_seed$;
-- RETRACK_FACTORY_PROFILE_BANK_SEED_END

-- RETRACK_FACTORY_ALL_MATERIALS_SEED_BEGIN
-- Mở đủ danh mục cho Factory seed để kiểm thử; không đổi hồ sơ pháp lý/ngân hàng/nhu cầu.
-- DB đã có dữ liệu: sao lưu và chạy riêng khối này với SET LOCAL retrack.seed_demo='on'.
DO $factory_all_materials$
DECLARE
    seed_admin UUID := '00000000-0000-0000-0000-000000000001';
    item RECORD; marker UUID; previous TEXT; materials TEXT;
    all_codes TEXT := 'PET,HDPE,PVC,PAPER,CARDBOARD,ALUMINUM,IRON,STEEL,COPPER,ELECTRONIC_WASTE,OTHER';
BEGIN
    IF current_setting('retrack.seed_demo',true) IS DISTINCT FROM 'on' THEN RETURN; END IF;
    PERFORM id FROM users WHERE id=seed_admin AND email='admin@retrack.vn' AND role='ADMIN' AND is_active FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Cần đúng tài khoản Admin seed đang hoạt động.'; END IF;
    FOR item IN SELECT * FROM (VALUES
        ('00000000-0000-0000-0000-000000000020'::uuid,'00000000-0000-0000-0000-000000000006'::uuid,'factory@retrack.vn'),
        ('00000000-0000-0000-0000-000000000021'::uuid,'00000000-0000-0000-0000-000000000007'::uuid,'factory2@retrack.vn'),
        ('00000000-0000-0000-0000-000000000022'::uuid,'00000000-0000-0000-0000-000000000008'::uuid,'factory3@retrack.vn'),
        ('d8200000-0000-4000-8000-000000000001'::uuid,'d8300000-0000-4000-8000-000000000001'::uuid,'factory.driver-local@retrack.test')
    ) v(factory_id,owner_id,email) LOOP
        IF item.email='factory.driver-local@retrack.test'
            AND NOT EXISTS(SELECT 1 FROM factories WHERE id=item.factory_id)
            AND NOT EXISTS(SELECT 1 FROM users WHERE id=item.owner_id) THEN CONTINUE; END IF;
        PERFORM id FROM users WHERE id=item.owner_id FOR UPDATE;
        PERFORM id FROM factories WHERE id=item.factory_id FOR UPDATE;
        IF NOT EXISTS(SELECT 1 FROM factories f JOIN users u ON u.id=f.owner_id
            WHERE f.id=item.factory_id AND f.owner_id=item.owner_id AND u.email=item.email AND u.role='FACTORY') THEN
            RAISE EXCEPTION 'Factory seed % không khớp tài khoản; không ghi đè.',item.factory_id;
        END IF;
        IF NOT EXISTS(SELECT 1 FROM users WHERE id=item.owner_id AND is_active) THEN CONTINUE; END IF;
        marker := md5('retrack-factory-all-materials-v1-'||item.factory_id)::uuid;
        IF EXISTS(SELECT 1 FROM audit_logs WHERE id=marker) THEN
            IF NOT EXISTS(SELECT 1 FROM audit_logs WHERE id=marker AND user_id=seed_admin
                AND action='SEED_FACTORY_MATERIALS' AND entity_name='Factory' AND entity_id=item.factory_id
                AND new_data::jsonb->>'Source'='SEED_FACTORY_ALL_MATERIALS_V1') THEN
                RAISE EXCEPTION 'Mã lịch sử bổ sung vật liệu đã được dùng cho dữ liệu khác.';
            END IF;
            CONTINUE;
        END IF;
        SELECT accepted_materials INTO previous FROM factories WHERE id=item.factory_id;
        SELECT string_agg(code,',' ORDER BY code) INTO materials FROM (
            SELECT DISTINCT upper(trim(value)) AS code
            FROM unnest(string_to_array(coalesce(previous,'')||','||all_codes,',')) value
            WHERE trim(value)<>''
        ) codes;
        UPDATE factories SET accepted_materials=materials WHERE id=item.factory_id;
        INSERT INTO audit_logs(id,user_id,action,entity_name,entity_id,old_data,new_data,created_at)
        VALUES(marker,seed_admin,'SEED_FACTORY_MATERIALS','Factory',item.factory_id,
            jsonb_build_object('AcceptedMaterials',previous)::text,
            jsonb_build_object('AcceptedMaterials',materials,'Source','SEED_FACTORY_ALL_MATERIALS_V1')::text,NOW());
    END LOOP;
END $factory_all_materials$;
-- RETRACK_FACTORY_ALL_MATERIALS_SEED_END

-- RETRACK_SEED_END

COMMIT;

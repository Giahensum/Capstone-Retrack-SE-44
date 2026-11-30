// Khớp giới hạn của API POST /api/seller/pickups/upload (10MB).
export const MAX_IMAGE_BYTES = 10 * 1024 * 1024;
export const IMAGE_TOO_LARGE_MESSAGE = 'Kích thước ảnh tối đa là 10MB';

/** Tách ảnh hợp lệ và ảnh quá lớn để chặn ngay trên trình duyệt, trước khi gửi lên server. */
export function splitBySize(files) {
  const accepted = [];
  const oversized = [];
  for (const file of files) (file.size > MAX_IMAGE_BYTES ? oversized : accepted).push(file);
  return { accepted, oversized };
}

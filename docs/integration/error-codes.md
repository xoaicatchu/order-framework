# Danh mục mã phản hồi

Áp dụng chuẩn VNPT Tier-1 (skill `vnpt-backend` §3.4–3.5). `messageCode` cố định cho máy; `message` hiện trả tiếng Việt (bản dịch `en` theo `Accept-Language` là việc tiếp theo, xem bảng dưới).

## Mã khung

| Mã | HTTP | Khi nào | vi | en |
|---|---|---|---|---|
| API-00000 | 200/201 | Thành công | Thành công | Success |
| API-00400 | 400 | JSON hỏng, sai kiểu tham số, Idempotency-Key sai độ dài | Yêu cầu không đúng định dạng. | Malformed request. |
| API-00401 | 401 | Thiếu/sai/hết hạn token | Thiếu hoặc sai access token. | Missing or invalid access token. |
| API-00403 | 403 | Đăng nhập nhưng không có quyền | Bạn không có quyền thực hiện thao tác này. | You are not allowed to perform this action. |
| API-00404 | 404 | Không tồn tại hoặc thuộc tenant khác | Không tìm thấy tài nguyên. | Resource not found. |
| API-00405 | 405 | Sai method | Phương thức HTTP không được hỗ trợ. | Method not allowed. |
| API-00409 | 409 | Trùng dữ liệu, sửa đồng thời, Idempotency-Key xung đột | Dữ liệu đã tồn tại / đã bị thay đổi. | Conflict. |
| API-00410 | 410 | Endpoint token local đã tắt | — | Gone. |
| API-00415 | 415 | Sai Content-Type | Content-Type không được hỗ trợ. | Unsupported media type. |
| API-00422 | 400 | Lỗi validate từng trường, kèm `messageFields` | Dữ liệu không hợp lệ. | Validation failed. |
| API-00429 | 429 | Vượt hạn mức, kèm `Retry-After` | Bạn gửi quá nhiều yêu cầu. | Too many requests. |
| API-00500 | 500 | Lỗi không lường trước (chi tiết chỉ trong log) | Đã có lỗi hệ thống xảy ra. | Unexpected server error. |
| API-00600 | 400 | Vi phạm ràng buộc DB (FK, NOT NULL, CHECK) | Dữ liệu vi phạm ràng buộc của hệ thống. | Database constraint violated. |

## Mã domain (tiền tố ORD, HTTP 422 trừ khi ghi khác)

| Mã | Khi nào | vi | en |
|---|---|---|---|
| ORD-06001 | Chuyển trạng thái đơn không hợp lệ | Không thể chuyển đơn hàng từ … sang … | Invalid order status transition. |
| ORD-06002 | Đơn đã hủy | Đơn hàng đã bị hủy trước đó. | Order already cancelled. |
| ORD-06003 | Hủy đơn đã giao/đang giao | Không thể hủy đơn hàng ở trạng thái … | Order can no longer be cancelled. |
| ORD-06004 | Hủy đơn khi chưa xác nhận (`isConfirmed=false`), `data` chứa thông tin đơn | Bạn có chắc chắn muốn hủy đơn hàng …? | Cancellation requires confirmation. |
| ORD-06005 | Đưa đơn về Pending | Không thể đưa đơn hàng về trạng thái Pending. | Order cannot return to Pending. |
| ORD-06006 | Hủy qua endpoint cập nhật trạng thái | Hãy dùng chức năng hủy đơn. | Use the cancel endpoint. |
| ORD-06101 | Sửa/xóa vai trò hệ thống | Không được sửa/xóa vai trò mặc định của hệ thống. | System roles are immutable. |
| ORD-06102 | Gán vai trò cho người không thuộc tenant | Người dùng không phải thành viên của đơn vị. | User is not a tenant member. |
| ORD-06103 | Quyền/vai trò không hợp lệ | Có quyền/vai trò không hợp lệ. | Invalid role or permission. |
| ORD-06104 (403) | Vai trò tenant chứa System:Root | Vai trò của đơn vị không được chứa quyền System:Root. | Tenant roles cannot contain System:Root. |
| ORD-06201 | Mẫu in Liquid sai cú pháp | Lỗi cú pháp mẫu in. | Invalid report template. |
| ORD-06202 | Mẫu in/báo cáo vượt kích thước | Vượt quá kích thước cho phép. | Report too large. |
| ORD-06203 | Định dạng xuất không hỗ trợ | (dự phòng) | Unsupported format. |
| ORD-CON001 (409) | Tên vai trò trùng trong tenant | Tên vai trò đã tồn tại trong đơn vị. | Role name already exists. |

Thêm mã mới: khai báo hằng trong `src/Order.Domain/Common/Exceptions/OrderErrorCodes.cs`, thêm dòng vào bảng này (đủ vi/en), và thêm acceptance test.

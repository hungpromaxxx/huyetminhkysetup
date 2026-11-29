# HMK Chia File

Mở **HMK-ChiaFile.exe** trên Windows có .NET Framework 4.5 trở lên. Ứng dụng chạy ngoại tuyến, dưới tài khoản người dùng thường.

## Chia và gửi lần đầu

1. Trong **Chia tệp**, chọn tệp nguồn, đặt tên các phần và chọn thư mục lưu.
2. Nhập dung lượng. Mặc định là **24 MB**. Mỗi MB bằng 1.000.000 byte. **Dễ cập nhật** dùng số MB đã chọn làm giới hạn trên. **Chia đều** dùng đúng dung lượng đã chọn cho mọi phần trừ phần cuối.
3. Bấm **Chia tệp**, chuyển sang **Xuất để gửi**, chọn một thư mục trống rồi bấm **Xuất để gửi**. Gửi toàn bộ nội dung thư mục này, gồm bản kê `.hmk.json` và các tệp `.part`.

## Gửi bản cập nhật

Giữ bộ chia trên máy. Chia phiên bản mới với cùng tên các phần, thư mục lưu, số MB và kiểu chia. Ở **Xuất để gửi**, chọn **Phần thay đổi từ lần chia trước**. Bên nhận chép các phần mới và bản kê mới vào thư mục đang giữ bộ cũ, đồng ý thay bản kê rồi ghép lại.

Ứng dụng xác định phần thay đổi theo nội dung. Một thay đổi trong tệp ZIP được nén lại có thể ảnh hưởng nhiều phần. Nếu bên nhận đã bỏ qua một lần cập nhật, chọn **Toàn bộ các phần** để đồng bộ.

## Ghép lại

Trong **Ghép lại**, chọn bản kê, bấm **Ghép và lưu…** rồi chọn nơi lưu tệp khôi phục. Ứng dụng đọc các phần theo thứ tự trong bản kê và đối chiếu SHA-256 của từng phần và cả tệp. Các phần giống hệt nhau chỉ cần lưu và gửi một lần.

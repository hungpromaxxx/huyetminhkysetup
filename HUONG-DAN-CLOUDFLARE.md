# Đưa dữ liệu Huyết Minh Ký lên Cloudflare R2

## 1. Gộp dữ liệu trên Windows

1. Đặt 15 tệp từ `hmk-data-01.zip` đến `hmk-data-15.zip` trong cùng thư mục. Giữ nguyên tên và định dạng.
2. Chạy `HMK-Setup.exe` trên VPS Windows x64 có giao diện desktop. Mở **Admincontrol → Phát hành → Chọn thư mục và gộp ZIP**.
3. Chọn thư mục chứa 15 tệp. Lưu thành `hmk-data-full.zip` trên ổ NTFS còn trống ít nhất 7 GB. Khi hoàn tất, thanh trạng thái hiện đường dẫn bản gộp. Bên trong là 15 ZIP nguyên bản đã được đối chiếu kích thước và SHA-256.

Có thể gộp trên một máy Windows x64 khác bằng PowerShell, kể cả trước khi cài máy chủ.

```powershell
$p = Start-Process -FilePath ".\HMK-Setup.exe" -ArgumentList 'pack "D:\HMK\du-lieu" "D:\HMK\hmk-data-full.zip"' -Wait -PassThru
$p.ExitCode
```

Mã trả về 0 nghĩa là gộp thành công. Lệnh yêu cầu tệp đích mới. Ba bản cho người chơi (`HMK.zip`, `HMK.apk`, `HMK.ipa`) để riêng, đặt cạnh bộ cài trên VPS để tự nhập và bật nút tải tương ứng trên web.

## 2. Tạo kho và khóa truy cập

1. Trong Cloudflare, mở **R2 Object Storage → Create bucket**. Ví dụ dưới dùng tên `hmk-downloads`. Nếu tên này đã được dùng trong tài khoản, chọn tên khác và thay trong lệnh.
2. Mở phần quản lý API token của R2. Tạo token **Object Read & Write** giới hạn ở đúng bucket vừa tạo.
3. Lưu **Access Key ID**, **Secret Access Key** và **S3 endpoint** do Cloudflare hiển thị. Endpoint có dạng `https://<ACCOUNT_ID>.r2.cloudflarestorage.com`. Nếu bucket thuộc khu vực pháp lý riêng, dùng chính xác endpoint trên màn hình.

## 3. Tải ZIP lên

Cài AWS CLI v2 trên máy chứa bản gộp rồi mở PowerShell. Lệnh đầu sẽ hỏi hai khóa truy cập, vùng và định dạng đầu ra. Điền vùng `auto`, định dạng `json`. Chỉ nhập khóa trên máy của anh. [Tải AWS CLI cho Windows](https://awscli.amazonaws.com/AWSCLIV2.msi)

```powershell
aws configure --profile hmk-r2
$endpoint = Read-Host "S3 endpoint cua bucket R2"
$bucket = "hmk-downloads"
$zip = "D:\HMK\hmk-data-full.zip"
aws s3 cp "$zip" "s3://$bucket/hmk-data-full.zip" --profile hmk-r2 --region auto --endpoint-url "$endpoint" --content-type application/zip
if ($LASTEXITCODE -ne 0) { throw "Tai len R2 that bai" }
$remote = aws s3api head-object --bucket "$bucket" --key "hmk-data-full.zip" --query ContentLength --output text --profile hmk-r2 --region auto --endpoint-url "$endpoint"
if ($LASTEXITCODE -ne 0 -or [int64]$remote -ne (Get-Item -LiteralPath $zip).Length) { throw "Kich thuoc tren R2 chua khop" }
```

AWS CLI tự chia lần tải thành nhiều phần. Tổng dung lượng 15 ZIP gốc là 6.575.724.892 byte. Hãy so sánh với dung lượng của **tệp gộp thực tế** như lệnh trên, vì ZIP gộp còn có phần danh mục.

## 4. Lấy link tải và nối với bộ cài

1. Trong bucket chọn **Settings → Custom Domains → Add**. Điền `data.huyetminhky.com`, xác nhận và chờ trạng thái **Active**. Tên miền cần nằm trong cùng tài khoản Cloudflare.
2. Mở liên kết trên mạng khác và kiểm tra tải được tệp. Nếu dùng đúng tên trong hướng dẫn, địa chỉ sẽ là `https://data.huyetminhky.com/hmk-data-full.zip`.
3. Trên VPS mở **Admincontrol → Email và SePay → Đọc cấu hình**. Dán **toàn bộ URL tệp ZIP** vào **Nguồn tải HTTPS**. Với bộ dữ liệu gốc, để trống **Khóa công khai Ed25519**. Bấm **Lưu cấu hình**.
4. Chọn **Phát hành → Cài từ nguồn HTTPS**. Chờ báo đã xác minh và kích hoạt. Bộ cài đọc ZIP gộp, kiểm lại SHA-256 cả 15 phần và cài dữ liệu. Khi cài qua mạng, nên chừa ít nhất 25 GB cho bản gộp, bộ đệm và bản giải nén, cộng thêm dung lượng các bản cũ đang giữ.

Tên miền dữ liệu và tên miền trang game phục vụ hai việc riêng. Bản ghi A của `huyetminhky.com` trỏ tới VPS `180.93.111.254`. VPS cần mở TCP 80 và 443 để cấp chứng chỉ và phục vụ web. Sau khi tên miền gốc có HTTPS, có thể bật Cloudflare **Full (strict)**. Trong Admincontrol chọn **Máy chủ → Kiểm tra IP và HTTPS**.

[Tải đối tượng lên R2](https://developers.cloudflare.com/r2/objects/upload-objects/) · [AWS CLI với R2](https://developers.cloudflare.com/r2/examples/aws/aws-cli/) · [Tên miền công khai cho bucket](https://developers.cloudflare.com/r2/buckets/public-buckets/)

# AsyncVideoProcessing — Tuần 2 (Chương 2: Xây dựng RESTful API)

Dự án **.NET 10** sử dụng **ASP.NET Core Minimal API** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 2:** Chuẩn hóa thiết kế RESTful API (Contracts DTO, status code chuẩn, header `Location`, chuẩn hóa lỗi `ApiError`), vẫn lưu trữ dữ liệu trong bộ nhớ (`in-memory`). Chưa tích hợp Database, RabbitMQ hay SignalR.

## Cấu trúc thư mục

```text
AsyncVideoProcessing/
├── AsyncVideoProcessing.slnx
├── README.md
└── src/
    ├── Media.Api/
    │   ├── Contracts/
    │   │   ├── ApiError.cs
    │   │   ├── CreateJobRequest.cs
    │   │   ├── CreateVideoRequest.cs
    │   │   ├── VideoDto.cs
    │   │   └── VideoJobDto.cs
    │   ├── Media.Api.csproj
    │   └── Program.cs
    └── Media.Client/
        ├── Media.Client.csproj
        └── Program.cs
```

## Endpoints của `Media.Api`

| Method | Route | Mô tả | Mã phản hồi |
| :--- | :--- | :--- | :--- |
| `GET` | `/` | Kiểm tra trạng thái dịch vụ | `200 OK` |
| `GET` | `/videos` | Lấy danh sách video (hỗ trợ lọc tùy chọn `?status=...`) | `200 OK` |
| `GET` | `/videos/{id:guid}` | Lấy chi tiết video theo `id` | `200 OK` / `404 NotFound` (`VIDEO_NOT_FOUND`) |
| `POST` | `/videos` | Tạo mới video (`Title`, `FileName` không rỗng), kèm header `Location: /videos/{id}` | `201 Created` / `400 BadRequest` |
| `POST` | `/videos/{id:guid}/jobs` | Tạo job xử lý video (`TaskType`: `thumbnail`, `metadata`, `transcode`), `Status = "queued"`, kèm header `Location: /jobs/{jobId}` | `201 Created` / `400 BadRequest` (`INVALID_TASK_TYPE`) / `404 NotFound` (`VIDEO_NOT_FOUND`) |
| `GET` | `/jobs/{id:guid}` | Lấy chi tiết job theo `id` | `200 OK` / `404 NotFound` (`JOB_NOT_FOUND`) |

## Hướng dẫn build và chạy kiểm thử

### 1. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 2. Chạy `Media.Api` (mặc định lắng nghe tại `http://localhost:5000`)

```bash
dotnet run --project src/Media.Api
```

### 3. Chạy kịch bản kiểm thử 5 bước bằng `Media.Client` (ở terminal khác)

```bash
dotnet run --project src/Media.Client
# Hoặc truyền URL tùy chỉnh qua args[0]:
dotnet run --project src/Media.Client -- http://localhost:5000
```

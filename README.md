# AsyncVideoProcessing — Tuần 3 (Chương 3: Giao tiếp thời gian thực với SignalR)

Dự án **.NET 10** sử dụng **ASP.NET Core Minimal API** và **SignalR** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 3:** Giữ nguyên toàn bộ 5 RESTful API và DTO của Tuần 2, bổ sung giao tiếp thời gian thực bằng **SignalR** (`/hubs/jobs`) và mô phỏng tác vụ xử lý nền thread-safe (`in-memory` + `lock`). Chưa tích hợp RabbitMQ, Database, gRPC hay GraphQL.

## Cấu trúc thư mục

```text
De-tai-14/
├── AsyncVideoProcessing.slnx
├── README.md
└── src/
    ├── Media.Api/
    │   ├── Contracts/
    │   │   ├── ApiError.cs
    │   │   ├── CreateJobRequest.cs
    │   │   ├── CreateVideoRequest.cs
    │   │   ├── JobStatusMessage.cs
    │   │   ├── VideoDto.cs
    │   │   └── VideoJobDto.cs
    │   ├── Hubs/
    │   │   ├── JobGroups.cs
    │   │   └── VideoJobHub.cs
    │   ├── Media.Api.csproj
    │   └── Program.cs
    └── Media.Client/
        ├── Media.Client.csproj
        └── Program.cs
```

## RESTful Endpoints & SignalR Hub của `Media.Api`

| Giao thức | Route / Method | Mô tả |
| :--- | :--- | :--- |
| HTTP | `GET /` | Kiểm tra trạng thái dịch vụ (`200 OK`) |
| HTTP | `GET /videos?status=...` | Lấy danh sách video, hỗ trợ lọc theo trạng thái (`200 OK`) |
| HTTP | `GET /videos/{id:guid}` | Lấy chi tiết video (`200 OK` / `404 VIDEO_NOT_FOUND`) |
| HTTP | `POST /videos` | Tạo mới video (`201 Created` / `400 INVALID_VIDEO_REQUEST`) |
| HTTP | `POST /videos/{id:guid}/jobs` | Tạo job (`queued`), trả ngay `201 Created` và chạy mô phỏng nền (`processing` 50% sau 1s → `completed` 100% sau 2s) |
| HTTP | `GET /jobs/{id:guid}` | Lấy chi tiết job (`200 OK` / `404 JOB_NOT_FOUND`) |
| SignalR | `/hubs/jobs` (`WatchJob(jobId)`) | Đăng ký vào nhóm `job:{jobId}` để nhận sự kiện thời gian thực `JobStatusChanged` (`JobStatusMessage`) |

## Hướng dẫn build và chạy kiểm thử

### 1. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 2. Chạy `Media.Api` (mặc định lắng nghe tại `http://localhost:5000`)

```bash
dotnet run --project src/Media.Api
```

### 3. Chạy kịch bản kiểm thử 5 bước SignalR bằng `Media.Client` (ở terminal khác)

```bash
dotnet run --project src/Media.Client
# Hoặc truyền URL tùy chỉnh qua args[0]:
dotnet run --project src/Media.Client -- http://localhost:5000
```

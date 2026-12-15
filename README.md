# AsyncVideoProcessing — Tuần 4 (Chương 4: API phía máy khách với GraphQL)

Dự án **.NET 10** sử dụng **ASP.NET Core Minimal API**, **SignalR** và **GraphQL tối giản (`SimpleGraphqlExecutor`)** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 4:** Giữ nguyên toàn bộ 5 RESTful API và SignalR Hub (`/hubs/jobs`) của Tuần 2 & Tuần 3, bổ sung endpoint `POST /graphql` với bộ thực thi tối giản `SimpleGraphqlExecutor` (không dùng package ngoài, không gRPC, không RabbitMQ, không Database).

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
    │   │   ├── GraphqlRequest.cs
    │   │   ├── GraphqlResponse.cs
    │   │   ├── JobStatusMessage.cs
    │   │   ├── VideoDto.cs
    │   │   └── VideoJobDto.cs
    │   ├── Graphql/
    │   │   └── SimpleGraphqlExecutor.cs
    │   ├── Hubs/
    │   │   ├── JobGroups.cs
    │   │   └── VideoJobHub.cs
    │   ├── Media.Api.csproj
    │   └── Program.cs
    └── Media.Client/
        ├── Media.Client.csproj
        └── Program.cs
```

## Endpoints của `Media.Api`

| Giao thức | Route / Method | Mô tả |
| :--- | :--- | :--- |
| HTTP (REST) | `GET /` | Kiểm tra trạng thái dịch vụ (`200 OK`) |
| HTTP (REST) | `GET /videos?status=...` | Lấy danh sách video, hỗ trợ lọc theo trạng thái (`200 OK`) |
| HTTP (REST) | `GET /videos/{id:guid}` | Lấy chi tiết video (`200 OK` / `404 VIDEO_NOT_FOUND`) |
| HTTP (REST) | `POST /videos` | Tạo mới video (`201 Created` / `400 INVALID_VIDEO_REQUEST`) |
| HTTP (REST) | `POST /videos/{id:guid}/jobs` | Tạo job (`queued`), trả ngay `201 Created` và chạy mô phỏng nền qua SignalR |
| HTTP (REST) | `GET /jobs/{id:guid}` | Lấy chi tiết job (`200 OK` / `404 JOB_NOT_FOUND`) |
| SignalR | `/hubs/jobs` (`WatchJob(jobId)`) | Đăng ký vào nhóm `job:{jobId}` để nhận sự kiện `JobStatusChanged` |
| GraphQL | `POST /graphql` | Thực thi truy vấn `query { videos { ... } }` với các trường: `id`, `title`, `fileName`, `status`, `uploadedAt`, `jobCount` (`200 OK` / `400 BadRequest`) |

## Hướng dẫn build và chạy kiểm thử

### 1. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 2. Chạy `Media.Api` (mặc định lắng nghe tại `http://localhost:5000`)

```bash
dotnet run --project src/Media.Api
```

### 3. Chạy `Media.Client` (ở terminal khác)

Chạy đầy đủ luồng kiểm thử REST + SignalR (Tuần 3) và 3 truy vấn GraphQL (Tuần 4):

```bash
dotnet run --project src/Media.Client
# Hoặc truyền URL tùy chỉnh qua args[0]:
dotnet run --project src/Media.Client -- http://localhost:5000
```

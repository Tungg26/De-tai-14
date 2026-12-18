# AsyncVideoProcessing — Tuần 5 (Chương 5: Giao tiếp giữa các dịch vụ với gRPC)

Dự án **.NET 10** kết hợp **RESTful Minimal API**, **SignalR**, **GraphQL (`SimpleGraphqlExecutor`)** và **gRPC nội bộ (`MediaAnalyzer.GrpcService`)** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 5:** Giữ nguyên toàn bộ 5 RESTful API, SignalR Hub (`/hubs/jobs`) và GraphQL (`/graphql`) của các tuần trước; bổ sung dịch vụ gRPC `MediaAnalyzer.GrpcService` để kiểm tra định dạng và trả metadata video cho `Media.Api` (chưa thêm RabbitMQ hay Database).

## Cấu trúc thư mục

```text
De-tai-14/
├── AsyncVideoProcessing.slnx
├── README.md
└── src/
    ├── Media.Api/
    │   ├── appsettings.json
    │   ├── Contracts/
    │   ├── Graphql/
    │   ├── Hubs/
    │   ├── Media.Api.csproj
    │   └── Program.cs
    ├── Media.Client/
    │   ├── Media.Client.csproj
    │   └── Program.cs
    └── MediaAnalyzer.GrpcService/
        ├── Protos/
        │   └── media_analyzer.proto
        ├── Services/
        │   └── MediaAnalyzerServiceImpl.cs
        ├── MediaAnalyzer.GrpcService.csproj
        └── Program.cs
```

## Kiến trúc dịch vụ Tuần 5

- **`MediaAnalyzer.GrpcService`** (mặc định lắng nghe `http://localhost:5001`, HTTP/2):
  - Cung cấp RPC `MediaAnalyzerService.AnalyzeVideo(AnalyzeVideoRequest) -> AnalyzeVideoReply`.
  - Chỉ chấp nhận định dạng `.mp4`, `.mkv`, `.mov`; sai định dạng ném `RpcException(StatusCode.InvalidArgument, ...)`.
- **`Media.Api`** (mặc định lắng nghe `http://localhost:5000`):
  - Giữ nguyên 5 RESTful endpoints, SignalR Hub `/hubs/jobs` và `POST /graphql` (bổ sung thêm `durationSeconds`, `resolution`, `codec`).
  - `POST /videos` gọi gRPC `AnalyzeVideoAsync` (deadline 5 giây) tới `Services:MediaAnalyzerUrl` (mặc định `http://localhost:5001`):
    - `InvalidArgument` → `400 BadRequest` (`INVALID_VIDEO_FILE`)
    - Lỗi gRPC khác (`Unavailable`, `DeadlineExceeded`, ...) → `503 ServiceUnavailable` (`ANALYZER_UNAVAILABLE`)

## Hướng dẫn build và chạy kiểm thử

### 1. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 2. Chạy `MediaAnalyzer.GrpcService` (Terminal 1 — cổng `5001`, HTTP/2)

```bash
dotnet run --project src/MediaAnalyzer.GrpcService
```

### 3. Chạy `Media.Api` (Terminal 2 — cổng `5000`)

```bash
dotnet run --project src/Media.Api
```

### 4. Chạy `Media.Client` (Terminal 3)

```bash
dotnet run --project src/Media.Client
# Hoặc truyền URL tùy chỉnh qua args[0]:
dotnet run --project src/Media.Client -- http://localhost:5000
```

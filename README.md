# AsyncVideoProcessing — Tuần 6 (Chương 6: Truyền thông bất đồng bộ qua RabbitMQ và Worker)

Dự án **.NET 10** kết hợp **RESTful Minimal API**, **SignalR**, **GraphQL**, **gRPC** và **hàng đợi RabbitMQ + Worker Service độc lập** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 6:** Giữ nguyên 5 RESTful API, SignalR Hub (`/hubs/jobs`), GraphQL (`/graphql`) và gRPC (`MediaAnalyzer.GrpcService`); tách xử lý job nền sang `Media.Worker` qua RabbitMQ (`video_jobs_queue`). Chưa cài Pub/Sub bắn ngược từ Worker về API (Tuần 7) và chưa cài Database / File Storage thật (Tuần 8).

## Cấu trúc thư mục

```text
De-tai-14/
├── AsyncVideoProcessing.slnx
├── README.md
└── src/
    ├── Media.Api/
    │   ├── Messaging/
    │   │   ├── IRabbitMqPublisher.cs
    │   │   └── RabbitMqPublisher.cs
    │   └── ...
    ├── Media.Client/
    ├── Media.Messaging/
    │   ├── Media.Messaging.csproj
    │   ├── QueueNames.cs
    │   └── VideoJobQueuedMessage.cs
    ├── Media.Worker/
    │   ├── appsettings.json
    │   ├── Media.Worker.csproj
    │   ├── Program.cs
    │   └── VideoProcessingWorker.cs
    └── MediaAnalyzer.GrpcService/
```

## Luồng xử lý Tuần 6

1. `Media.Api` (`POST /videos/{id:guid}/jobs`) tạo job `Status = "queued"`, đẩy `VideoJobQueuedMessage` dạng JSON (`Persistent = true`) vào queue `video_jobs_queue` (`durable: true`) rồi trả ngay `201 Created` (nếu RabbitMQ không khả dụng → `503 ServiceUnavailable` kèm `ApiError("QUEUE_UNAVAILABLE", ...)`).
2. `Media.Worker` (`VideoProcessingWorker`) kết nối RabbitMQ với `BasicQosAsync(0, 1, false)`, nhận từng job, mô phỏng thời gian xử lý (`thumbnail`: 2s, `metadata`: 1s, `transcode`: 3s), ghi log kết quả và gọi `BasicAckAsync` (hoặc `BasicNackAsync(requeue: false)` khi gặp lỗi).

## Hướng dẫn build và chạy kiểm thử

### 1. Khởi chạy RabbitMQ (Docker)

```bash
docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 rabbitmq:3-management
```

### 2. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 3. Chạy các dịch vụ (4 terminal)

```powershell
# Terminal 1: gRPC Server (http://localhost:5001)
dotnet run --project src/MediaAnalyzer.GrpcService

# Terminal 2: Worker tiêu thụ RabbitMQ
dotnet run --project src/Media.Worker

# Terminal 3: Media.Api (http://localhost:5000)
dotnet run --project src/Media.Api

# Terminal 4: Media.Client
dotnet run --project src/Media.Client
```

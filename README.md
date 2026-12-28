# AsyncVideoProcessing — Tuần 7 (Chương 7: Kiến trúc hướng sự kiện và Pub/Sub)

Dự án **.NET 10** kết hợp **RESTful Minimal API**, **GraphQL**, **gRPC**, **hàng đợi RabbitMQ**, **Pub/Sub Topic Exchange** và **SignalR Bridge (`Media.NotificationApi`)** cho đề tài **Hệ thống xử lý video bất đồng bộ (Asynchronous Video Processing System)**.

> **Phạm vi Tuần 7:** Giữ nguyên 5 RESTful API, GraphQL (`/graphql`), gRPC (`MediaAnalyzer.GrpcService`) và queue công việc `video_jobs_queue` từ Tuần 6; bổ sung mô hình Pub/Sub (Topic Exchange `media.events` + queue riêng `media.notifications.job-completed` + cầu nối SignalR trong `Media.NotificationApi`). Chưa cài Database hay File Storage thật (Tuần 8).

## Cấu trúc thư mục

```text
De-tai-14/
├── AsyncVideoProcessing.slnx
├── README.md
└── src/
    ├── Media.Api/                   # REST + GraphQL + gRPC client + RabbitMQ producer (port 5000)
    ├── Media.Client/                # Console test client E2E (REST + SignalR + GraphQL + gRPC)
    ├── Media.Messaging/             # Contracts & hằng số MessagingNames, QueueNames
    ├── Media.NotificationApi/       # Pub/Sub subscriber + NotificationStore + SignalR Hub (port 5300)
    ├── Media.Worker/                # Background worker xử lý job & publish VideoJobCompletedEvent
    └── MediaAnalyzer.GrpcService/   # gRPC metadata/validation service (port 5001, HTTP/2)
```

## Luồng hướng sự kiện (Pub/Sub) Tuần 7

```text
Media.Client
  ├── (SignalR) WatchJob(jobId) ──────────────────► Media.NotificationApi (:5300)
  ├── (REST) POST /videos ──────► Media.Api (:5000) ──(gRPC)──► MediaAnalyzer.GrpcService (:5001)
  └── (REST) POST /videos/{id}/jobs ──► Media.Api
                                           │
                                           ▼ (queue: video_jobs_queue)
                                     Media.Worker
                                           │
                                           ▼ (topic exchange: media.events, key: video.job.completed)
                                  [queue: media.notifications.job-completed]
                                           │
                                           ▼
                                  Media.NotificationApi
                                    ├── Khử trùng lặp theo JobId & lưu NotificationStore
                                    └── Đẩy SignalR "JobCompleted" tới group job:{jobId}
```

## Hằng số Messaging (`Media.Messaging.MessagingNames`)

| Hằng số | Giá trị |
| :--- | :--- |
| `VideoJobsQueue` | `video_jobs_queue` |
| `MediaEventsExchange` | `media.events` (Topic, `durable: true`) |
| `VideoJobCompletedRoutingKey` | `video.job.completed` |
| `NotificationQueue` | `media.notifications.job-completed` (`durable: true`) |

## Endpoints của `Media.NotificationApi`

| Giao thức | Route / Method | Mô tả |
| :--- | :--- | :--- |
| HTTP | `GET /` | Kiểm tra trạng thái dịch vụ (`200 OK`) |
| HTTP | `GET /api/jobs/{jobId:guid}/notifications` | Lấy thông báo hoàn thành của job từ `NotificationStore` (`200 OK` / `404 NotFound`) |
| SignalR | `/hubs/jobs` (`WatchJob(jobId)`) | Đăng ký vào nhóm `job:{jobId}` để nhận sự kiện `JobCompleted` |

## Hướng dẫn build và chạy kiểm thử

### 1. Khởi chạy RabbitMQ (Docker)

```bash
docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 rabbitmq:3-management
```

### 2. Build toàn bộ solution

```bash
dotnet build AsyncVideoProcessing.slnx
```

### 3. Chạy 5 tiến trình (5 terminal)

```powershell
# Terminal 1: gRPC Server (http://localhost:5001)
dotnet run --project src/MediaAnalyzer.GrpcService

# Terminal 2: Notification API + SignalR Bridge (http://localhost:5300)
dotnet run --project src/Media.NotificationApi

# Terminal 3: Worker xử lý job & publish sự kiện
dotnet run --project src/Media.Worker

# Terminal 4: Media.Api (http://localhost:5000)
dotnet run --project src/Media.Api

# Terminal 5: Media.Client (mặc định args[0]=http://localhost:5000 args[1]=http://localhost:5300)
dotnet run --project src/Media.Client
```

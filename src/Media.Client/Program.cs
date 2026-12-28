using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

var apiBaseUrl = (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
    ? args[0]
    : "http://localhost:5000").TrimEnd('/');

var notificationApiBaseUrl = (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1])
    ? args[1]
    : "http://localhost:5300").TrimEnd('/');

using var mediaApiClient = new HttpClient
{
    BaseAddress = new Uri($"{apiBaseUrl}/")
};

using var notificationApiClient = new HttpClient
{
    BaseAddress = new Uri($"{notificationApiBaseUrl}/")
};

var hubUrl = $"{notificationApiBaseUrl}/hubs/jobs";
await using var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl)
    .WithAutomaticReconnect()
    .Build();

var jobCompletedTcs = new TaskCompletionSource<JobNotificationDto>(
    TaskCreationOptions.RunContinuationsAsynchronously);

connection.On<JobNotificationDto>("JobCompleted", notification =>
{
    Console.WriteLine(
        $"[SignalR JobCompleted] JobId={notification.JobId} | VideoId={notification.VideoId} | " +
        $"TaskType={notification.TaskType} | Status={notification.Status} | Progress={notification.Progress}% | " +
        $"OutputResult={notification.OutputResult} | CompletedAt={notification.CompletedAt:O}");

    jobCompletedTcs.TrySetResult(notification);
});

Console.WriteLine("=== Media.Client - Kiem thu End-to-End Pub/Sub & SignalR Bridge (Tuan 7) ===");
Console.WriteLine($"Media.Api URL             : {apiBaseUrl}");
Console.WriteLine($"Media.NotificationApi URL : {notificationApiBaseUrl}");
Console.WriteLine($"SignalR Hub URL           : {hubUrl}");
Console.WriteLine();

try
{
    // Buoc 1: Mo ket noi SignalR toi Media.NotificationApi
    Console.WriteLine("[Buoc 1] Mo ket noi SignalR toi Media.NotificationApi...");
    await connection.StartAsync();
    Console.WriteLine($"SignalR connected! ConnectionId: {connection.ConnectionId}");
    Console.WriteLine();

    // Buoc 2: Gui POST /videos (qua gRPC) va POST /videos/{id}/jobs (day vao RabbitMQ) toi Media.Api
    Console.WriteLine("[Buoc 2] Gui POST /videos va POST /videos/{id}/jobs (TaskType = \"thumbnail\") toi Media.Api");
    var createVideoRequest = new CreateVideoRequest(
        Title: "Bai giang Pub/Sub Event-Driven",
        FileName: "chapter7-pubsub.mp4");

    using var createVideoResponse = await mediaApiClient.PostAsJsonAsync("videos", createVideoRequest);
    if (createVideoResponse.StatusCode != HttpStatusCode.Created)
    {
        var body = await createVideoResponse.Content.ReadAsStringAsync();
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos, but received {(int)createVideoResponse.StatusCode} {createVideoResponse.StatusCode}. Body: {body}");
    }

    var createdVideo = await createVideoResponse.Content.ReadFromJsonAsync<VideoDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoDto.");

    Console.WriteLine($"Created Video   -> Id: {createdVideo.Id} | Status: {createdVideo.Status}");
    Console.WriteLine(
        $"Metadata (gRPC) -> DurationSeconds: {createdVideo.DurationSeconds}s | " +
        $"Resolution: {createdVideo.Resolution} | Codec: {createdVideo.Codec}");

    using var createJobResponse = await mediaApiClient.PostAsJsonAsync(
        $"videos/{createdVideo.Id}/jobs",
        new CreateJobRequest(TaskType: "thumbnail"));

    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        var body = await createJobResponse.Content.ReadAsStringAsync();
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos/{{id}}/jobs, but received {(int)createJobResponse.StatusCode} {createJobResponse.StatusCode}. Body: {body}");
    }

    var createdJob = await createJobResponse.Content.ReadFromJsonAsync<VideoJobDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoJobDto.");

    Console.WriteLine($"Created Job     -> Id: {createdJob.Id} | TaskType: {createdJob.TaskType} | Status: {createdJob.Status}");
    Console.WriteLine();

    // Buoc 3: Goi WatchJob(jobId) tren hub cua Media.NotificationApi
    Console.WriteLine($"[Buoc 3] Dang ky theo doi job qua SignalR: WatchJob(\"{createdJob.Id}\")");
    await connection.InvokeAsync("WatchJob", createdJob.Id.ToString());
    Console.WriteLine($"Joined group job:{createdJob.Id}");
    Console.WriteLine();

    // Buoc 4: Cho su kien "JobCompleted" tu Media.NotificationApi (timeout 15s)
    Console.WriteLine("[Buoc 4] Cho su kien 'JobCompleted' tu Pub/Sub -> SignalR (timeout 15s)...");
    var timeoutTask = Task.Delay(TimeSpan.FromSeconds(15));
    var finishedTask = await Task.WhenAny(jobCompletedTcs.Task, timeoutTask);

    if (finishedTask != jobCompletedTcs.Task)
    {
        throw new TimeoutException(
            "Timeout (15s) waiting for 'JobCompleted' event from Media.NotificationApi. " +
            "Ensure RabbitMQ, Media.Worker, and Media.NotificationApi are running.");
    }

    var signalRNotification = await jobCompletedTcs.Task;
    Console.WriteLine();

    // Buoc 5: Goi GET /api/jobs/{jobId}/notifications tren Media.NotificationApi de doi chieu
    Console.WriteLine($"[Buoc 5] Goi GET /api/jobs/{createdJob.Id}/notifications de doi chieu");
    using var getNotificationResponse = await notificationApiClient.GetAsync($"api/jobs/{createdJob.Id}/notifications");
    getNotificationResponse.EnsureSuccessStatusCode();

    var storedNotification = await getNotificationResponse.Content.ReadFromJsonAsync<JobNotificationDto>()
        ?? throw new InvalidOperationException("Failed to deserialize JobNotificationDto.");

    Console.WriteLine(
        $"REST GET /api/jobs/{createdJob.Id}/notifications -> " +
        $"Status={storedNotification.Status}, Progress={storedNotification.Progress}%, " +
        $"OutputResult={storedNotification.OutputResult}");

    var isMatched =
        storedNotification.JobId == signalRNotification.JobId &&
        storedNotification.VideoId == signalRNotification.VideoId &&
        string.Equals(storedNotification.TaskType, signalRNotification.TaskType, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(storedNotification.Status, signalRNotification.Status, StringComparison.OrdinalIgnoreCase) &&
        storedNotification.Progress == signalRNotification.Progress &&
        string.Equals(storedNotification.OutputResult, signalRNotification.OutputResult, StringComparison.Ordinal);

    if (!isMatched)
    {
        throw new InvalidOperationException(
            $"Mismatch between SignalR notification ({signalRNotification}) and REST notification ({storedNotification}).");
    }

    Console.WriteLine("Xac nhan thanh cong: Su kien SignalR 'JobCompleted' khop hoan toan voi NotificationStore!");
    Console.WriteLine();

    // =========================================================================
    // Phan kiem thu loi gRPC qua REST API (Tuan 5)
    // =========================================================================
    Console.WriteLine("=== Kiem thu gRPC Validation Error (POST /videos voi file sai dinh dang) ===");
    using (var invalidFileResponse = await mediaApiClient.PostAsJsonAsync(
        "videos",
        new CreateVideoRequest(Title: "Video sai dinh dang", FileName: "demo.txt")))
    {
        Console.WriteLine($"POST /videos (demo.txt) -> Status: {(int)invalidFileResponse.StatusCode} {invalidFileResponse.StatusCode}");
        if (invalidFileResponse.StatusCode != HttpStatusCode.BadRequest)
        {
            throw new InvalidOperationException(
                $"Expected 400 BadRequest for invalid video file, but received {(int)invalidFileResponse.StatusCode} {invalidFileResponse.StatusCode}.");
        }

        var apiError = await invalidFileResponse.Content.ReadFromJsonAsync<ApiError>();
        Console.WriteLine($"  ApiError -> Code: {apiError?.Code} | Message: {apiError?.Message}");
    }
    Console.WriteLine();

    // =========================================================================
    // Phan kiem thu GraphQL (Tuan 4 + metadata Tuan 5)
    // =========================================================================
    Console.WriteLine("=== Kiem thu GraphQL API (POST /graphql) ===");
    var prettyJsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true
    };

    const string query1 = "query { videos { id title status } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 1 - Rut gon cho danh sach] {query1}");
    using (var gqlResp1 = await mediaApiClient.PostAsJsonAsync("graphql", new GraphqlRequest(query1)))
    {
        gqlResp1.EnsureSuccessStatusCode();
        var payload1 = await gqlResp1.Content.ReadFromJsonAsync<JsonElement>();
        Console.WriteLine($"Status: {(int)gqlResp1.StatusCode} {gqlResp1.StatusCode}");
        Console.WriteLine(JsonSerializer.Serialize(payload1, prettyJsonOptions));
    }

    const string query2 = "query { videos { id title fileName status jobCount durationSeconds resolution codec uploadedAt } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 2 - Dashboard quan tri] {query2}");
    using (var gqlResp2 = await mediaApiClient.PostAsJsonAsync("graphql", new GraphqlRequest(query2)))
    {
        gqlResp2.EnsureSuccessStatusCode();
        var payload2 = await gqlResp2.Content.ReadFromJsonAsync<JsonElement>();
        Console.WriteLine($"Status: {(int)gqlResp2.StatusCode} {gqlResp2.StatusCode}");
        Console.WriteLine(JsonSerializer.Serialize(payload2, prettyJsonOptions));
    }

    const string query3 = "query { videos { id invalidField } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 3 - Kiem tra xu ly loi] {query3}");
    using (var gqlResp3 = await mediaApiClient.PostAsJsonAsync("graphql", new GraphqlRequest(query3)))
    {
        Console.WriteLine($"Status: {(int)gqlResp3.StatusCode} {gqlResp3.StatusCode}");
        if (gqlResp3.StatusCode != HttpStatusCode.BadRequest)
        {
            throw new InvalidOperationException(
                $"Expected 400 BadRequest for invalid GraphQL query, but received {(int)gqlResp3.StatusCode} {gqlResp3.StatusCode}.");
        }

        var errorResponse = await gqlResp3.Content.ReadFromJsonAsync<GraphqlResponse>();
        Console.WriteLine(JsonSerializer.Serialize(errorResponse, prettyJsonOptions));
        Console.WriteLine("Danh sach loi tu Errors:");
        foreach (var err in errorResponse?.Errors ?? [])
        {
            Console.WriteLine($"  - {err}");
        }
    }

    Console.WriteLine();
    Console.WriteLine("=== Hoan tat toan bo kich ban kiem thu Tuan 7 (Pub/Sub + SignalR Bridge)! ===");
}
catch (HttpRequestException ex)
{
    Console.Error.WriteLine($"HTTP/SignalR connection error: {ex.Message}");
    Console.Error.WriteLine("Make sure RabbitMQ, MediaAnalyzer.GrpcService, Media.Worker, Media.Api and Media.NotificationApi are running.");
    Environment.ExitCode = 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Test scenario failed: {ex.Message}");
    Environment.ExitCode = 1;
}

public sealed record VideoDto(
    Guid Id,
    string Title,
    string FileName,
    string Status,
    DateTimeOffset UploadedAt,
    int DurationSeconds,
    string Resolution,
    string Codec);

public sealed record CreateVideoRequest(
    string Title,
    string FileName);

public sealed record VideoJobDto(
    Guid Id,
    Guid VideoId,
    string TaskType,
    string Status,
    string? OutputResult,
    DateTimeOffset CreatedAt);

public sealed record CreateJobRequest(
    string TaskType);

public sealed record ApiError(
    string Code,
    string Message);

public sealed record JobNotificationDto(
    Guid JobId,
    Guid VideoId,
    string TaskType,
    string Status,
    int Progress,
    string OutputResult,
    DateTimeOffset CompletedAt);

public sealed record GraphqlRequest(string Query);

public sealed record GraphqlResponse(
    JsonElement? Data,
    string[]? Errors);

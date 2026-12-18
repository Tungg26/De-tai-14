using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

var apiBaseUrl = (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
    ? args[0]
    : "http://localhost:5000").TrimEnd('/');

using var httpClient = new HttpClient
{
    BaseAddress = new Uri($"{apiBaseUrl}/")
};

var hubUrl = $"{apiBaseUrl}/hubs/jobs";
await using var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl)
    .WithAutomaticReconnect()
    .Build();

var jobCompletedTcs = new TaskCompletionSource<JobStatusMessage>(
    TaskCreationOptions.RunContinuationsAsynchronously);

connection.On<JobStatusMessage>("JobStatusChanged", message =>
{
    Console.WriteLine(
        $"[SignalR] JobId={message.JobId} | VideoId={message.VideoId} | TaskType={message.TaskType} | " +
        $"Status={message.Status} | Progress={message.Progress}% | " +
        $"OutputResult={message.OutputResult ?? "<null>"} | UpdatedAt={message.UpdatedAt:O}");

    if (message.Status.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
        message.Status.Equals("failed", StringComparison.OrdinalIgnoreCase))
    {
        jobCompletedTcs.TrySetResult(message);
    }
});

Console.WriteLine("=== Media.Client - Kiem thu REST + SignalR + GraphQL + gRPC (Tuan 5) ===");
Console.WriteLine($"API Base URL: {apiBaseUrl}");
Console.WriteLine($"SignalR Hub : {hubUrl}");
Console.WriteLine();

try
{
    // Buoc 1: Mo ket noi SignalR
    Console.WriteLine("[Buoc 1] Mo ket noi SignalR...");
    await connection.StartAsync();
    Console.WriteLine($"SignalR connected! ConnectionId: {connection.ConnectionId}");
    Console.WriteLine();

    // Buoc 2: Goi REST API POST /videos (se goi gRPC MediaAnalyzer) va POST /videos/{id}/jobs
    Console.WriteLine("[Buoc 2] Goi POST /videos (qua gRPC MediaAnalyzer) va POST /videos/{id}/jobs (TaskType = \"thumbnail\")");
    var createVideoRequest = new CreateVideoRequest(
        Title: "Bai giang gRPC Microservices",
        FileName: "chapter5-grpc.mp4");

    using var createVideoResponse = await httpClient.PostAsJsonAsync("videos", createVideoRequest);
    if (createVideoResponse.StatusCode != HttpStatusCode.Created)
    {
        var body = await createVideoResponse.Content.ReadAsStringAsync();
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos, but received {(int)createVideoResponse.StatusCode} {createVideoResponse.StatusCode}. Body: {body}");
    }

    var createdVideo = await createVideoResponse.Content.ReadFromJsonAsync<VideoDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoDto.");

    Console.WriteLine($"Created Video -> Id: {createdVideo.Id} | Status: {createdVideo.Status}");
    Console.WriteLine(
        $"Metadata (gRPC) -> DurationSeconds: {createdVideo.DurationSeconds}s | " +
        $"Resolution: {createdVideo.Resolution} | Codec: {createdVideo.Codec}");

    using var createJobResponse = await httpClient.PostAsJsonAsync(
        $"videos/{createdVideo.Id}/jobs",
        new CreateJobRequest(TaskType: "thumbnail"));

    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos/{{id}}/jobs, but received {(int)createJobResponse.StatusCode} {createJobResponse.StatusCode}.");
    }

    var createdJob = await createJobResponse.Content.ReadFromJsonAsync<VideoJobDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoJobDto.");

    Console.WriteLine($"Created Job   -> Id: {createdJob.Id} | TaskType: {createdJob.TaskType} | Status: {createdJob.Status}");
    Console.WriteLine();

    // Buoc 3: Dang ky nhan thong bao cho job vua tao
    Console.WriteLine($"[Buoc 3] Dang ky theo doi job qua SignalR: WatchJob(\"{createdJob.Id}\")");
    await connection.InvokeAsync("WatchJob", createdJob.Id.ToString());
    Console.WriteLine($"Joined group job:{createdJob.Id}");
    Console.WriteLine();

    // Buoc 4: Cho nhan thong bao SignalR (processing 50% -> completed 100%) voi timeout 10 giay
    Console.WriteLine("[Buoc 4] Cho thong bao tien trinh SignalR (timeout 10s)...");
    var timeoutTask = Task.Delay(TimeSpan.FromSeconds(10));
    var finishedTask = await Task.WhenAny(jobCompletedTcs.Task, timeoutTask);

    if (finishedTask != jobCompletedTcs.Task)
    {
        throw new TimeoutException("Timeout (10s) waiting for final SignalR JobStatusChanged notification.");
    }

    var finalSignalRMessage = await jobCompletedTcs.Task;
    Console.WriteLine($"Da nhan trang thai cuoi tu SignalR: Status={finalSignalRMessage.Status}, Progress={finalSignalRMessage.Progress}%, OutputResult={finalSignalRMessage.OutputResult}");
    Console.WriteLine();

    // Buoc 5: Goi lai REST API GET /jobs/{jobId} de xac nhan trang thai cuoi cung va OutputResult
    Console.WriteLine($"[Buoc 5] Goi GET /jobs/{createdJob.Id} de doi chieu trang thai cuoi cung");
    using var getJobResponse = await httpClient.GetAsync($"jobs/{createdJob.Id}");
    getJobResponse.EnsureSuccessStatusCode();

    var fetchedJob = await getJobResponse.Content.ReadFromJsonAsync<VideoJobDto>()
        ?? throw new InvalidOperationException("Failed to deserialize VideoJobDto from GET /jobs/{id}.");

    Console.WriteLine($"REST GET /jobs/{createdJob.Id} -> Status={fetchedJob.Status}, OutputResult={fetchedJob.OutputResult ?? "<null>"}");

    var statusMatched = string.Equals(fetchedJob.Status, finalSignalRMessage.Status, StringComparison.OrdinalIgnoreCase);
    var outputMatched = string.Equals(fetchedJob.OutputResult, finalSignalRMessage.OutputResult, StringComparison.Ordinal);

    if (!statusMatched || !outputMatched)
    {
        throw new InvalidOperationException(
            $"Mismatch between SignalR and REST! SignalR=({finalSignalRMessage.Status}, {finalSignalRMessage.OutputResult}), REST=({fetchedJob.Status}, {fetchedJob.OutputResult})");
    }

    Console.WriteLine("Xac nhan thanh cong: Trang thai va OutputResult tu REST API khop hoan toan voi SignalR!");
    Console.WriteLine();

    // =========================================================================
    // Phan kiem thu loi gRPC qua REST API (Tuan 5)
    // =========================================================================
    Console.WriteLine("=== Kiem thu gRPC Validation Error (Tuan 5: POST /videos voi file sai dinh dang) ===");
    using (var invalidFileResponse = await httpClient.PostAsJsonAsync(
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

    // Truy van 1 (Rut gon cho danh sach)
    const string query1 = "query { videos { id title status } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 1 - Rut gon cho danh sach] {query1}");
    using (var gqlResp1 = await httpClient.PostAsJsonAsync("graphql", new GraphqlRequest(query1)))
    {
        gqlResp1.EnsureSuccessStatusCode();
        var payload1 = await gqlResp1.Content.ReadFromJsonAsync<JsonElement>();
        Console.WriteLine($"Status: {(int)gqlResp1.StatusCode} {gqlResp1.StatusCode}");
        Console.WriteLine(JsonSerializer.Serialize(payload1, prettyJsonOptions));
    }

    // Truy van 2 (Cho Dashboard quan tri - bao gom metadata tu gRPC)
    const string query2 = "query { videos { id title fileName status jobCount durationSeconds resolution codec uploadedAt } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 2 - Dashboard quan tri] {query2}");
    using (var gqlResp2 = await httpClient.PostAsJsonAsync("graphql", new GraphqlRequest(query2)))
    {
        gqlResp2.EnsureSuccessStatusCode();
        var payload2 = await gqlResp2.Content.ReadFromJsonAsync<JsonElement>();
        Console.WriteLine($"Status: {(int)gqlResp2.StatusCode} {gqlResp2.StatusCode}");
        Console.WriteLine(JsonSerializer.Serialize(payload2, prettyJsonOptions));
    }

    // Truy van 3 (Kiem tra xu ly loi)
    const string query3 = "query { videos { id invalidField } }";
    Console.WriteLine();
    Console.WriteLine($"[GraphQL 3 - Kiem tra xu ly loi] {query3}");
    using (var gqlResp3 = await httpClient.PostAsJsonAsync("graphql", new GraphqlRequest(query3)))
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
    Console.WriteLine("=== Hoan tat toan bo kich ban kiem thu Tuan 5! ===");
}
catch (HttpRequestException ex)
{
    Console.Error.WriteLine($"HTTP/SignalR connection error: {ex.Message}");
    Console.Error.WriteLine("Make sure MediaAnalyzer.GrpcService and Media.Api are running before executing Media.Client.");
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

public sealed record JobStatusMessage(
    Guid JobId,
    Guid VideoId,
    string TaskType,
    string Status,
    int Progress,
    string? OutputResult,
    DateTimeOffset UpdatedAt);

public sealed record GraphqlRequest(string Query);

public sealed record GraphqlResponse(
    JsonElement? Data,
    string[]? Errors);

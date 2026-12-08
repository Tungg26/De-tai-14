using System.Net;
using System.Net.Http.Json;

var apiBaseUrl = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
    ? args[0]
    : "http://localhost:5000";

using var httpClient = new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/")
};

Console.WriteLine($"=== Media.Client - Kich ban kiem thu RESTful API (Tuan 2) ===");
Console.WriteLine($"Target API: {httpClient.BaseAddress}");
Console.WriteLine();

try
{
    // Buoc 1: GET /videos
    Console.WriteLine("[Buoc 1] GET /videos");
    using var listResponse = await httpClient.GetAsync("videos");
    listResponse.EnsureSuccessStatusCode();

    var videos = await listResponse.Content.ReadFromJsonAsync<List<VideoDto>>() ?? [];
    Console.WriteLine($"Status: {(int)listResponse.StatusCode} {listResponse.StatusCode} | Total videos: {videos.Count}");
    foreach (var v in videos)
    {
        Console.WriteLine($"  - [{v.Id}] {v.Title} ({v.FileName}) | Status: {v.Status} | UploadedAt: {v.UploadedAt:O}");
    }
    Console.WriteLine();

    // Buoc 2: POST /videos
    Console.WriteLine("[Buoc 2] POST /videos");
    var createVideoRequest = new CreateVideoRequest(
        Title: "Bai giang RESTful API",
        FileName: "chapter2-restful.mp4");

    using var createVideoResponse = await httpClient.PostAsJsonAsync("videos", createVideoRequest);
    if (createVideoResponse.StatusCode != HttpStatusCode.Created)
    {
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos, but received {(int)createVideoResponse.StatusCode} {createVideoResponse.StatusCode}.");
    }

    var createdVideo = await createVideoResponse.Content.ReadFromJsonAsync<VideoDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoDto.");

    Console.WriteLine($"Status: {(int)createVideoResponse.StatusCode} {createVideoResponse.StatusCode}");
    Console.WriteLine($"Location: {createVideoResponse.Headers.Location}");
    Console.WriteLine($"Created Video -> Id: {createdVideo.Id} | Status: {createdVideo.Status} | UploadedAt: {createdVideo.UploadedAt:O}");
    Console.WriteLine();

    // Buoc 3: POST /videos/{id}/jobs (TaskType = "thumbnail")
    Console.WriteLine($"[Buoc 3] POST /videos/{createdVideo.Id}/jobs (TaskType = \"thumbnail\")");
    var createJobRequest = new CreateJobRequest(TaskType: "thumbnail");

    using var createJobResponse = await httpClient.PostAsJsonAsync($"videos/{createdVideo.Id}/jobs", createJobRequest);
    if (createJobResponse.StatusCode != HttpStatusCode.Created)
    {
        throw new InvalidOperationException(
            $"Expected 201 Created from POST /videos/{{id}}/jobs, but received {(int)createJobResponse.StatusCode} {createJobResponse.StatusCode}.");
    }

    var createdJob = await createJobResponse.Content.ReadFromJsonAsync<VideoJobDto>()
        ?? throw new InvalidOperationException("Failed to deserialize created VideoJobDto.");

    Console.WriteLine($"Status: {(int)createJobResponse.StatusCode} {createJobResponse.StatusCode}");
    Console.WriteLine($"Location: {createJobResponse.Headers.Location}");
    Console.WriteLine($"Created Job -> Id: {createdJob.Id} | VideoId: {createdJob.VideoId} | TaskType: {createdJob.TaskType} | Status: {createdJob.Status}");
    Console.WriteLine();

    // Buoc 4: GET /jobs/{jobId} va GET /videos/{id}
    Console.WriteLine($"[Buoc 4] GET /jobs/{createdJob.Id} & GET /videos/{createdVideo.Id}");

    using var getJobResponse = await httpClient.GetAsync($"jobs/{createdJob.Id}");
    getJobResponse.EnsureSuccessStatusCode();
    var fetchedJob = await getJobResponse.Content.ReadFromJsonAsync<VideoJobDto>();
    Console.WriteLine($"GET /jobs/{createdJob.Id} -> {(int)getJobResponse.StatusCode} {getJobResponse.StatusCode}");
    if (fetchedJob is not null)
    {
        Console.WriteLine($"  Job: Id={fetchedJob.Id}, VideoId={fetchedJob.VideoId}, TaskType={fetchedJob.TaskType}, Status={fetchedJob.Status}, OutputResult={fetchedJob.OutputResult ?? "<null>"}, CreatedAt={fetchedJob.CreatedAt:O}");
    }

    using var getVideoResponse = await httpClient.GetAsync($"videos/{createdVideo.Id}");
    getVideoResponse.EnsureSuccessStatusCode();
    var fetchedVideo = await getVideoResponse.Content.ReadFromJsonAsync<VideoDto>();
    Console.WriteLine($"GET /videos/{createdVideo.Id} -> {(int)getVideoResponse.StatusCode} {getVideoResponse.StatusCode}");
    if (fetchedVideo is not null)
    {
        Console.WriteLine($"  Video: Id={fetchedVideo.Id}, Title={fetchedVideo.Title}, FileName={fetchedVideo.FileName}, Status={fetchedVideo.Status}, UploadedAt={fetchedVideo.UploadedAt:O}");
    }
    Console.WriteLine();

    // Buoc 5: Kiem thu xu ly loi 400 BadRequest va 404 NotFound
    Console.WriteLine("[Buoc 5] Kiem thu loi 400 BadRequest va 404 NotFound");

    // 5a. Gui TaskType sai -> 400 BadRequest
    using var invalidTaskResponse = await httpClient.PostAsJsonAsync(
        $"videos/{createdVideo.Id}/jobs",
        new CreateJobRequest(TaskType: "invalid_task"));

    var badRequestError = await invalidTaskResponse.Content.ReadFromJsonAsync<ApiError>();
    Console.WriteLine($"POST /videos/{createdVideo.Id}/jobs (invalid_task) -> {(int)invalidTaskResponse.StatusCode} {invalidTaskResponse.StatusCode}");
    Console.WriteLine($"  ApiError -> Code: {badRequestError?.Code} | Message: {badRequestError?.Message}");

    // 5b. Gui GET /videos/{Guid.NewGuid()} -> 404 NotFound
    var missingVideoId = Guid.NewGuid();
    using var notFoundResponse = await httpClient.GetAsync($"videos/{missingVideoId}");

    var notFoundError = await notFoundResponse.Content.ReadFromJsonAsync<ApiError>();
    Console.WriteLine($"GET /videos/{missingVideoId} -> {(int)notFoundResponse.StatusCode} {notFoundResponse.StatusCode}");
    Console.WriteLine($"  ApiError -> Code: {notFoundError?.Code} | Message: {notFoundError?.Message}");
    Console.WriteLine();

    Console.WriteLine("=== Hoan tat 5 buoc kiem thu RESTful API! ===");
}
catch (HttpRequestException ex)
{
    Console.Error.WriteLine($"HTTP error while calling Media.Api: {ex.Message}");
    Console.Error.WriteLine("Make sure Media.Api is running before executing Media.Client.");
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
    DateTimeOffset UploadedAt);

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

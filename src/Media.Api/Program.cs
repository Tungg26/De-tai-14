using Grpc.Core;
using Grpc.Net.Client;
using Media.Api.Contracts;
using Media.Api.Graphql;
using Media.Api.Hubs;
using MediaAnalyzer.Grpc;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();

var mediaAnalyzerUrl = builder.Configuration["Services:MediaAnalyzerUrl"] ?? "http://localhost:5001";
builder.Services.AddSingleton(_ => GrpcChannel.ForAddress(mediaAnalyzerUrl));
builder.Services.AddSingleton(sp =>
    new MediaAnalyzerService.MediaAnalyzerServiceClient(sp.GetRequiredService<GrpcChannel>()));

var app = builder.Build();

var allowedTaskTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "thumbnail",
    "metadata",
    "transcode"
};

var syncLock = new Lock();
var videos = new List<VideoDto>
{
    new(
        Id: Guid.NewGuid(),
        Title: "Gioi thieu he thong xu ly video",
        FileName: "intro.mp4",
        Status: "uploaded",
        UploadedAt: DateTimeOffset.UtcNow.AddMinutes(-15),
        DurationSeconds: 95,
        Resolution: "1920x1080",
        Codec: "H.264"),
    new(
        Id: Guid.NewGuid(),
        Title: "Demo RESTful API Tuan 2",
        FileName: "restful-demo.mp4",
        Status: "uploaded",
        UploadedAt: DateTimeOffset.UtcNow.AddMinutes(-5),
        DurationSeconds: 180,
        Resolution: "1280x720",
        Codec: "H.264")
};
var jobs = new List<VideoJobDto>();
var graphqlExecutor = new SimpleGraphqlExecutor(videos, jobs, syncLock);

app.MapGet("/", () => Results.Ok(new
{
    service = "Media.Api",
    status = "running"
}));

// 1. GET /videos (ho tro query string tuy chon ?status=...)
app.MapGet("/videos", (string? status) =>
{
    lock (syncLock)
    {
        IEnumerable<VideoDto> query = videos;

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            query = query.Where(v => v.Status.Equals(normalizedStatus, StringComparison.OrdinalIgnoreCase));
        }

        return Results.Ok(query.ToList());
    }
});

// 2. GET /videos/{id:guid}
app.MapGet("/videos/{id:guid}", (Guid id) =>
{
    lock (syncLock)
    {
        var video = videos.FirstOrDefault(v => v.Id == id);
        if (video is null)
        {
            return Results.NotFound(new ApiError(
                Code: "VIDEO_NOT_FOUND",
                Message: $"Video with id '{id}' was not found."));
        }

        return Results.Ok(video);
    }
});

// 3. POST /videos (goi MediaAnalyzer.GrpcService de phan tich va xac thuc file video)
app.MapPost("/videos", async (
    CreateVideoRequest? request,
    MediaAnalyzerService.MediaAnalyzerServiceClient analyzerClient,
    CancellationToken ct) =>
{
    if (request is null ||
        string.IsNullOrWhiteSpace(request.Title) ||
        string.IsNullOrWhiteSpace(request.FileName))
    {
        return Results.BadRequest(new ApiError(
            Code: "INVALID_VIDEO_REQUEST",
            Message: "Title and FileName must not be empty."));
    }

    var title = request.Title.Trim();
    var fileName = request.FileName.Trim();

    AnalyzeVideoReply analysis;
    try
    {
        analysis = await analyzerClient.AnalyzeVideoAsync(
            new AnalyzeVideoRequest
            {
                Title = title,
                FileName = fileName
            },
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: ct);
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
    {
        return Results.BadRequest(new ApiError(
            Code: "INVALID_VIDEO_FILE",
            Message: ex.Status.Detail));
    }
    catch (RpcException ex)
    {
        return Results.Json(
            new ApiError(
                Code: "ANALYZER_UNAVAILABLE",
                Message: $"MediaAnalyzer gRPC service error ({ex.StatusCode}): {ex.Status.Detail}"),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    if (!analysis.IsValid)
    {
        return Results.BadRequest(new ApiError(
            Code: "INVALID_VIDEO_FILE",
            Message: "Video file did not pass validation."));
    }

    var newVideo = new VideoDto(
        Id: Guid.NewGuid(),
        Title: title,
        FileName: fileName,
        Status: "uploaded",
        UploadedAt: DateTimeOffset.UtcNow,
        DurationSeconds: analysis.DurationSeconds,
        Resolution: analysis.Resolution,
        Codec: analysis.Codec);

    lock (syncLock)
    {
        videos.Add(newVideo);
    }

    return Results.Created($"/videos/{newVideo.Id}", newVideo);
});

// 4. POST /videos/{id:guid}/jobs
app.MapPost("/videos/{id:guid}/jobs", (
    Guid id,
    CreateJobRequest? request,
    IHubContext<VideoJobHub> hubContext,
    ILogger<Program> logger) =>
{
    VideoJobDto newJob;

    lock (syncLock)
    {
        var videoExists = videos.Any(v => v.Id == id);
        if (!videoExists)
        {
            return Results.NotFound(new ApiError(
                Code: "VIDEO_NOT_FOUND",
                Message: $"Video with id '{id}' was not found."));
        }

        if (request is null ||
            string.IsNullOrWhiteSpace(request.TaskType) ||
            !allowedTaskTypes.Contains(request.TaskType.Trim()))
        {
            return Results.BadRequest(new ApiError(
                Code: "INVALID_TASK_TYPE",
                Message: "TaskType must be one of: thumbnail, metadata, transcode."));
        }

        var normalizedTaskType = request.TaskType.Trim().ToLowerInvariant();
        newJob = new VideoJobDto(
            Id: Guid.NewGuid(),
            VideoId: id,
            TaskType: normalizedTaskType,
            Status: "queued",
            OutputResult: null,
            CreatedAt: DateTimeOffset.UtcNow);

        jobs.Add(newJob);
    }

    // Chay tac vu mo phong nen khong chan response 201 Created
    _ = SimulateProcessingAsync(newJob, jobs, syncLock, hubContext, logger);

    return Results.Created($"/jobs/{newJob.Id}", newJob);
});

// 5. GET /jobs/{id:guid}
app.MapGet("/jobs/{id:guid}", (Guid id) =>
{
    lock (syncLock)
    {
        var job = jobs.FirstOrDefault(j => j.Id == id);
        if (job is null)
        {
            return Results.NotFound(new ApiError(
                Code: "JOB_NOT_FOUND",
                Message: $"Job with id '{id}' was not found."));
        }

        return Results.Ok(job);
    }
});

// 6. POST /graphql
app.MapPost("/graphql", (GraphqlRequest? request) =>
{
    var response = graphqlExecutor.Execute(request?.Query);
    return response.HasErrors
        ? Results.BadRequest(response)
        : Results.Ok(response);
});

app.MapHub<VideoJobHub>("/hubs/jobs");

app.Run();

static async Task SimulateProcessingAsync(
    VideoJobDto initialJob,
    List<VideoJobDto> jobs,
    Lock syncLock,
    IHubContext<VideoJobHub> hubContext,
    ILogger logger)
{
    var groupName = JobGroups.ForJob(initialJob.Id);

    try
    {
        // Buoc 1: Cho 1 giay -> chuyen trang thai "processing" (Progress = 50)
        await Task.Delay(TimeSpan.FromSeconds(1));

        UpdateJobState(jobs, syncLock, initialJob.Id, status: "processing", outputResult: null);

        var processingMessage = new JobStatusMessage(
            JobId: initialJob.Id,
            VideoId: initialJob.VideoId,
            TaskType: initialJob.TaskType,
            Status: "processing",
            Progress: 50,
            OutputResult: null,
            UpdatedAt: DateTimeOffset.UtcNow);

        await hubContext.Clients
            .Group(groupName)
            .SendAsync("JobStatusChanged", processingMessage);

        // Buoc 2: Cho 2 giay -> chuyen trang thai "completed" (Progress = 100)
        await Task.Delay(TimeSpan.FromSeconds(2));

        var outputResult = BuildOutputResult(initialJob.VideoId, initialJob.TaskType);
        UpdateJobState(jobs, syncLock, initialJob.Id, status: "completed", outputResult: outputResult);

        var completedMessage = new JobStatusMessage(
            JobId: initialJob.Id,
            VideoId: initialJob.VideoId,
            TaskType: initialJob.TaskType,
            Status: "completed",
            Progress: 100,
            OutputResult: outputResult,
            UpdatedAt: DateTimeOffset.UtcNow);

        await hubContext.Clients
            .Group(groupName)
            .SendAsync("JobStatusChanged", completedMessage);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error while simulating processing for job {JobId}", initialJob.Id);

        UpdateJobState(jobs, syncLock, initialJob.Id, status: "failed", outputResult: null);

        var failedMessage = new JobStatusMessage(
            JobId: initialJob.Id,
            VideoId: initialJob.VideoId,
            TaskType: initialJob.TaskType,
            Status: "failed",
            Progress: 0,
            OutputResult: null,
            UpdatedAt: DateTimeOffset.UtcNow);

        try
        {
            await hubContext.Clients
                .Group(groupName)
                .SendAsync("JobStatusChanged", failedMessage);
        }
        catch (Exception notifyEx)
        {
            logger.LogError(notifyEx, "Failed to push SignalR failure notification for job {JobId}", initialJob.Id);
        }
    }
}

static void UpdateJobState(
    List<VideoJobDto> jobs,
    Lock syncLock,
    Guid jobId,
    string status,
    string? outputResult)
{
    lock (syncLock)
    {
        var index = jobs.FindIndex(j => j.Id == jobId);
        if (index >= 0)
        {
            jobs[index] = jobs[index] with
            {
                Status = status,
                OutputResult = outputResult
            };
        }
    }
}

static string BuildOutputResult(Guid videoId, string taskType) => taskType switch
{
    "thumbnail" => $"/storage/{videoId}/thumbnail_output.jpg",
    "metadata" => $"/storage/{videoId}/metadata_output.json",
    "transcode" => $"/storage/{videoId}/transcode_output.mp4",
    _ => $"/storage/{videoId}/{taskType}_output.bin"
};

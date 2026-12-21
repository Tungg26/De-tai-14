using Grpc.Core;
using Grpc.Net.Client;
using Media.Api.Contracts;
using Media.Api.Graphql;
using Media.Api.Hubs;
using Media.Api.Messaging;
using Media.Messaging;
using MediaAnalyzer.Grpc;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();

var mediaAnalyzerUrl = builder.Configuration["Services:MediaAnalyzerUrl"] ?? "http://localhost:5001";
builder.Services.AddSingleton(_ => GrpcChannel.ForAddress(mediaAnalyzerUrl));
builder.Services.AddSingleton(sp =>
    new MediaAnalyzerService.MediaAnalyzerServiceClient(sp.GetRequiredService<GrpcChannel>()));

builder.Services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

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

// 4. POST /videos/{id:guid}/jobs (day job vao hang doi RabbitMQ)
app.MapPost("/videos/{id:guid}/jobs", async (
    Guid id,
    CreateJobRequest? request,
    IRabbitMqPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    VideoDto? video;
    lock (syncLock)
    {
        video = videos.FirstOrDefault(v => v.Id == id);
    }

    if (video is null)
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
    var newJob = new VideoJobDto(
        Id: Guid.NewGuid(),
        VideoId: id,
        TaskType: normalizedTaskType,
        Status: "queued",
        OutputResult: null,
        CreatedAt: DateTimeOffset.UtcNow);

    var queuedMessage = new VideoJobQueuedMessage(
        JobId: newJob.Id,
        VideoId: newJob.VideoId,
        FileName: video.FileName,
        TaskType: newJob.TaskType,
        CreatedAt: newJob.CreatedAt);

    try
    {
        await publisher.PublishJobAsync(queuedMessage, ct);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Failed to publish job {JobId} to RabbitMQ.", newJob.Id);
        return Results.Json(
            new ApiError(
                Code: "QUEUE_UNAVAILABLE",
                Message: $"Unable to publish job to RabbitMQ: {ex.Message}"),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    lock (syncLock)
    {
        jobs.Add(newJob);
    }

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

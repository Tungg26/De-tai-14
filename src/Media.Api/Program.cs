using Media.Api.Contracts;

var builder = WebApplication.CreateBuilder(args);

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
        UploadedAt: DateTimeOffset.UtcNow.AddMinutes(-15)),
    new(
        Id: Guid.NewGuid(),
        Title: "Demo RESTful API Tuan 2",
        FileName: "restful-demo.mp4",
        Status: "uploaded",
        UploadedAt: DateTimeOffset.UtcNow.AddMinutes(-5))
};
var jobs = new List<VideoJobDto>();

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

// 3. POST /videos
app.MapPost("/videos", (CreateVideoRequest? request) =>
{
    if (request is null ||
        string.IsNullOrWhiteSpace(request.Title) ||
        string.IsNullOrWhiteSpace(request.FileName))
    {
        return Results.BadRequest(new ApiError(
            Code: "INVALID_VIDEO_REQUEST",
            Message: "Title and FileName must not be empty."));
    }

    var newVideo = new VideoDto(
        Id: Guid.NewGuid(),
        Title: request.Title.Trim(),
        FileName: request.FileName.Trim(),
        Status: "uploaded",
        UploadedAt: DateTimeOffset.UtcNow);

    lock (syncLock)
    {
        videos.Add(newVideo);
    }

    return Results.Created($"/videos/{newVideo.Id}", newVideo);
});

// 4. POST /videos/{id:guid}/jobs
app.MapPost("/videos/{id:guid}/jobs", (Guid id, CreateJobRequest? request) =>
{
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
        var newJob = new VideoJobDto(
            Id: Guid.NewGuid(),
            VideoId: id,
            TaskType: normalizedTaskType,
            Status: "queued",
            OutputResult: null,
            CreatedAt: DateTimeOffset.UtcNow);

        jobs.Add(newJob);

        return Results.Created($"/jobs/{newJob.Id}", newJob);
    }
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

app.Run();

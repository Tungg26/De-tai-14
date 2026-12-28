using Media.NotificationApi.Hubs;
using Media.NotificationApi.Services;

var builder = WebApplication.CreateBuilder(args);

if (string.IsNullOrWhiteSpace(builder.Configuration["Urls"]) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://localhost:5300");
}

builder.Services.AddSignalR();
builder.Services.AddSingleton<NotificationStore>();
builder.Services.AddHostedService<RabbitMqJobCompletedSubscriber>();

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "Media.NotificationApi",
    status = "running"
}));

app.MapGet("/api/jobs/{jobId:guid}/notifications", (Guid jobId, NotificationStore store) =>
{
    if (!store.TryGet(jobId, out var notification) || notification is null)
    {
        return Results.NotFound(new
        {
            code = "NOTIFICATION_NOT_FOUND",
            message = $"Notification for job '{jobId}' was not found."
        });
    }

    return Results.Ok(notification);
});

app.MapHub<VideoJobHub>("/hubs/jobs");

app.Run();

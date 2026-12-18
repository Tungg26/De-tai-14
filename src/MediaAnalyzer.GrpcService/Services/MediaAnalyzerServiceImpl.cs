using Grpc.Core;
using MediaAnalyzer.Grpc;

namespace MediaAnalyzer.GrpcService.Services;

public sealed class MediaAnalyzerServiceImpl : MediaAnalyzerService.MediaAnalyzerServiceBase
{
    private static readonly string[] AllowedExtensions = [".mp4", ".mkv", ".mov"];

    private readonly ILogger<MediaAnalyzerServiceImpl> _logger;

    public MediaAnalyzerServiceImpl(ILogger<MediaAnalyzerServiceImpl> logger)
    {
        _logger = logger;
    }

    public override Task<AnalyzeVideoReply> AnalyzeVideo(
        AnalyzeVideoRequest request,
        ServerCallContext context)
    {
        var fileName = request.FileName?.Trim() ?? string.Empty;

        var hasValidExtension = !string.IsNullOrWhiteSpace(fileName) &&
            AllowedExtensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        if (!hasValidExtension)
        {
            _logger.LogWarning("Rejected invalid video file '{FileName}' (Title: '{Title}')", fileName, request.Title);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Dinh dang file video khong hop le (chi ho tro .mp4, .mkv, .mov)."));
        }

        _logger.LogInformation("Analyzed video '{FileName}' (Title: '{Title}') successfully", fileName, request.Title);

        var reply = new AnalyzeVideoReply
        {
            DurationSeconds = 120,
            Resolution = "1920x1080",
            Codec = "H.264",
            IsValid = true,
            Analyzer = "MediaAnalyzer.GrpcService"
        };

        return Task.FromResult(reply);
    }
}

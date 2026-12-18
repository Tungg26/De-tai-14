using System.Text.RegularExpressions;
using Media.Api.Contracts;

namespace Media.Api.Graphql;

public sealed partial class SimpleGraphqlExecutor
{
    private static readonly string[] SupportedFieldsOrder =
    [
        "id",
        "title",
        "fileName",
        "status",
        "uploadedAt",
        "jobCount",
        "durationSeconds",
        "resolution",
        "codec"
    ];

    public static readonly IReadOnlySet<string> SupportedVideoFields =
        new HashSet<string>(SupportedFieldsOrder, StringComparer.Ordinal);

    private readonly List<VideoDto> _videos;
    private readonly List<VideoJobDto> _jobs;
    private readonly Lock _syncLock;

    public SimpleGraphqlExecutor(List<VideoDto> videos, List<VideoJobDto> jobs, Lock syncLock)
    {
        _videos = videos;
        _jobs = jobs;
        _syncLock = syncLock;
    }

    public GraphqlResponse Execute(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return GraphqlResponse.FromError("GraphQL query must not be empty.");
        }

        var match = VideosQueryRegex().Match(query);
        if (!match.Success)
        {
            return GraphqlResponse.FromError(
                "Invalid GraphQL syntax. Expected format: query { videos { field1 field2 ... } }.");
        }

        var rawFields = match.Groups["fields"].Value;
        var requestedFields = rawFields
            .Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (requestedFields.Length == 0)
        {
            return GraphqlResponse.FromError("At least one field must be selected inside 'videos { ... }'.");
        }

        var invalidFields = requestedFields
            .Where(field => !SupportedVideoFields.Contains(field))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (invalidFields.Length > 0)
        {
            var supportedList = string.Join(", ", SupportedFieldsOrder);
            var errors = invalidFields
                .Select(field => $"Field '{field}' is not supported on Video. Supported fields: {supportedList}.")
                .ToArray();

            return GraphqlResponse.FromError(errors);
        }

        var uniqueFields = requestedFields
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        List<Dictionary<string, object?>> projectedVideos;

        lock (_syncLock)
        {
            var jobCountsByVideoId = _jobs
                .GroupBy(j => j.VideoId)
                .ToDictionary(g => g.Key, g => g.Count());

            projectedVideos = new List<Dictionary<string, object?>>(_videos.Count);

            foreach (var video in _videos)
            {
                var item = new Dictionary<string, object?>(uniqueFields.Length, StringComparer.Ordinal);

                foreach (var field in uniqueFields)
                {
                    item[field] = field switch
                    {
                        "id" => video.Id,
                        "title" => video.Title,
                        "fileName" => video.FileName,
                        "status" => video.Status,
                        "uploadedAt" => video.UploadedAt,
                        "jobCount" => jobCountsByVideoId.GetValueOrDefault(video.Id, 0),
                        "durationSeconds" => video.DurationSeconds,
                        "resolution" => video.Resolution,
                        "codec" => video.Codec,
                        _ => null
                    };
                }

                projectedVideos.Add(item);
            }
        }

        return GraphqlResponse.FromData(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["videos"] = projectedVideos
        });
    }

    [GeneratedRegex(@"^\s*query\s*\{\s*videos\s*\{\s*(?<fields>[^{}]+?)\s*\}\s*\}\s*$", RegexOptions.Singleline)]
    private static partial Regex VideosQueryRegex();
}

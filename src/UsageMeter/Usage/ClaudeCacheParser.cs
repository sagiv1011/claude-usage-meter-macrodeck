using System.Globalization;
using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>
/// Reads the usage cache Claude Code keeps in its own <c>.claude.json</c>
/// (<c>cachedUsageUtilization</c>). The key is not a documented interface, so every field is optional and
/// anything unexpected yields <see langword="null"/> rather than an exception.
/// </summary>
public static class ClaudeCacheParser
{
	private const string CacheProperty = "cachedUsageUtilization";

	private static readonly JsonDocumentOptions DocumentOptions = new()
	{
		AllowTrailingCommas = true,
		CommentHandling = JsonCommentHandling.Skip,
		MaxDepth = 256,
	};

	public static UsageSnapshot? Parse(ReadOnlyMemory<byte> json)
	{
		try
		{
			// JsonDocument tolerates keys that differ only by case, which .claude.json is known to contain.
			using var document = JsonDocument.Parse(json, DocumentOptions);
			return document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty(CacheProperty, out var cache)
					? ParseCache(cache)
					: null;
		}
		catch (JsonException)
		{
			// Claude Code may be halfway through rewriting the file. The next poll reads it again.
			return null;
		}
	}

	private static UsageSnapshot? ParseCache(JsonElement cache)
	{
		if (cache.ValueKind != JsonValueKind.Object
			|| !cache.TryGetProperty("fetchedAtMs", out var fetchedAtElement)
			|| fetchedAtElement.ValueKind != JsonValueKind.Number
			|| !fetchedAtElement.TryGetInt64(out var fetchedAtMs)
			|| !cache.TryGetProperty("utilization", out var utilization)
			|| utilization.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		var fiveHour = ParseWindow(utilization, "five_hour");
		var sevenDay = ParseWindow(utilization, "seven_day");
		if (fiveHour is null && sevenDay is null)
		{
			return null;
		}

		DateTimeOffset fetchedAt;
		try
		{
			fetchedAt = DateTimeOffset.FromUnixTimeMilliseconds(fetchedAtMs);
		}
		catch (ArgumentOutOfRangeException)
		{
			return null;
		}

		return new UsageSnapshot(fiveHour, sevenDay, fetchedAt, UsageSource.ClaudeCodeCache);
	}

	private static UsageWindow? ParseWindow(JsonElement utilization, string name)
	{
		if (!utilization.TryGetProperty(name, out var window)
			|| window.ValueKind != JsonValueKind.Object
			|| !window.TryGetProperty("utilization", out var percentElement)
			|| percentElement.ValueKind != JsonValueKind.Number
			|| !percentElement.TryGetDouble(out var percent)
			|| double.IsNaN(percent))
		{
			return null;
		}

		DateTimeOffset? resetsAt = null;
		if (window.TryGetProperty("resets_at", out var resetsElement)
			&& resetsElement.ValueKind == JsonValueKind.String
			&& DateTimeOffset.TryParse(
				resetsElement.GetString(),
				CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal,
				out var parsed))
		{
			resetsAt = parsed;
		}

		return new UsageWindow(percent, resetsAt);
	}
}

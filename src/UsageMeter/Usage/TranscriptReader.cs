using System.Globalization;
using System.Text;
using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>
/// Finds the context use of the most recent Claude Code conversation, from the transcript Claude Code writes
/// for every session (the Code tab of the desktop app included) under <c>~/.claude/projects</c>. Only the token
/// counts, model and folder of the last answer are read; message text is never parsed into anything kept.
/// </summary>
public sealed class TranscriptReader
{
	private const int TailBytes = 512 * 1024;

	private readonly string _projectsDirectory;
	private string? _lastFile;
	private DateTime _lastWrite;
	private UsageSnapshot? _last;

	public TranscriptReader(string projectsDirectory) => _projectsDirectory = projectsDirectory;

	public static string DefaultProjectsDirectory()
	{
		var configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
		var directory = string.IsNullOrWhiteSpace(configDirectory)
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
			: configDirectory;
		return Path.Combine(directory, "projects");
	}

	/// <summary>Returns the latest session reading, or the previous one when no transcript changed.</summary>
	public async Task<(UsageSnapshot? Snapshot, bool Changed)> ReadAsync(CancellationToken cancellationToken)
	{
		var newest = FindNewestTranscript();
		if (newest is null)
		{
			return (_last, false);
		}

		if (newest.FullName == _lastFile && newest.LastWriteTimeUtc == _lastWrite)
		{
			return (_last, false);
		}

		var tail = await ReadTailAsync(newest.FullName, cancellationToken).ConfigureAwait(false);
		var snapshot = ParseLastAnswer(tail, new DateTimeOffset(newest.LastWriteTimeUtc, TimeSpan.Zero));
		_lastFile = newest.FullName;
		_lastWrite = newest.LastWriteTimeUtc;
		if (snapshot is null)
		{
			return (_last, false);
		}

		_last = snapshot;
		return (snapshot, true);
	}

	private FileInfo? FindNewestTranscript()
	{
		try
		{
			var projects = new DirectoryInfo(_projectsDirectory);
			if (!projects.Exists)
			{
				return null;
			}

			// One level deep: subagent transcripts live in deeper folders and are not the open conversation.
			return projects.EnumerateDirectories()
				.SelectMany(project => project.EnumerateFiles("*.jsonl"))
				.MaxBy(file => file.LastWriteTimeUtc);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static async Task<string> ReadTailAsync(string path, CancellationToken cancellationToken)
	{
		await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
		var start = Math.Max(0, stream.Length - TailBytes);
		stream.Seek(start, SeekOrigin.Begin);
		var buffer = new byte[stream.Length - start];
		var read = 0;
		while (read < buffer.Length)
		{
			var count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
			if (count == 0)
			{
				break;
			}

			read += count;
		}

		return Encoding.UTF8.GetString(buffer, 0, read);
	}

	/// <summary>Walks the transcript from the end to the last main-conversation answer that carries token counts.</summary>
	public static UsageSnapshot? ParseLastAnswer(string transcriptTail, DateTimeOffset writtenAt)
	{
		var lines = transcriptTail.Split('\n');
		for (var i = lines.Length - 1; i >= 0; i--)
		{
			var line = lines[i];
			if (!line.Contains("\"assistant\"", StringComparison.Ordinal) || !line.Contains("\"usage\"", StringComparison.Ordinal))
			{
				continue;
			}

			var session = ParseLine(line);
			if (session is not null)
			{
				return new UsageSnapshot(null, null, writtenAt, UsageSource.Transcript, session);
			}
		}

		return null;
	}

	private static SessionInfo? ParseLine(string line)
	{
		try
		{
			using var document = JsonDocument.Parse(line);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !IsString(root, "type", "assistant")
				|| (root.TryGetProperty("isSidechain", out var sidechain) && sidechain.ValueKind == JsonValueKind.True)
				|| !root.TryGetProperty("message", out var message)
				|| message.ValueKind != JsonValueKind.Object
				|| !message.TryGetProperty("usage", out var usage)
				|| usage.ValueKind != JsonValueKind.Object)
			{
				return null;
			}

			var tokens = Count(usage, "input_tokens") + Count(usage, "cache_creation_input_tokens") + Count(usage, "cache_read_input_tokens");
			if (tokens <= 0)
			{
				return null;
			}

			var model = message.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String
				? modelElement.GetString()
				: null;
			if (model is "<synthetic>")
			{
				return null;
			}

			var cwd = root.TryGetProperty("cwd", out var cwdElement) && cwdElement.ValueKind == JsonValueKind.String
				? cwdElement.GetString()
				: null;

			return new SessionInfo(ModelNames.Display(model), ModelNames.FolderName(cwd), tokens);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static bool IsString(JsonElement element, string name, string expected) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == expected;

	private static long Count(JsonElement usage, string name) =>
		usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) ? count : 0;
}

public static class ModelNames
{
	/// <summary>"claude-opus-5-5" becomes "Opus 5.5"; "claude-sonnet-4-5-20250929[1m]" becomes "Sonnet 4.5".</summary>
	public static string? Display(string? modelId)
	{
		if (string.IsNullOrWhiteSpace(modelId))
		{
			return null;
		}

		var id = modelId;
		var bracket = id.IndexOf('[', StringComparison.Ordinal);
		if (bracket >= 0)
		{
			id = id[..bracket];
		}

		var parts = id.Split('-', StringSplitOptions.RemoveEmptyEntries)
			.Where(part => part != "claude" && !(part.Length == 8 && part.All(char.IsAsciiDigit)))
			.ToList();
		var family = parts.FirstOrDefault(part => !part.All(char.IsAsciiDigit));
		if (family is null)
		{
			return modelId;
		}

		var version = string.Join('.', parts.Where(part => part.All(char.IsAsciiDigit)));
		var name = char.ToUpper(family[0], CultureInfo.InvariantCulture) + family[1..];
		return version.Length > 0 ? name + " " + version : name;
	}

	public static string? FolderName(string? directory)
	{
		if (string.IsNullOrWhiteSpace(directory))
		{
			return null;
		}

		var trimmed = directory.TrimEnd('/', '\\');
		var separator = trimmed.LastIndexOfAny(['/', '\\']);
		return separator >= 0 ? trimmed[(separator + 1)..] : trimmed;
	}
}

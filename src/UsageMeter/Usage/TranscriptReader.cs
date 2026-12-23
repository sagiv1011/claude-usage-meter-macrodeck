using System.Globalization;
using System.Text;
using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>
/// Finds the context use of the conversation the user is in, from the transcript Claude Code writes for every
/// session (the Code tab of the desktop app included) under <c>~/.claude/projects</c>. That is the desktop app's
/// last focused conversation, or a newer terminal one. Only the token counts, model and folder of the last
/// answer are read; message text is never parsed into anything kept.
/// </summary>
public sealed class TranscriptReader
{
	private const int TailBytes = 512 * 1024;
	private const int LongTailBytes = 8 * 1024 * 1024;

	private readonly string _projectsDirectory;
	private readonly DesktopSessions? _desktop;
	private readonly ContextWindows? _windows;
	private string? _lastFile;
	private DateTime _lastWrite;
	private UsageSnapshot? _parsed;
	private UsageSnapshot? _last;

	public TranscriptReader(string projectsDirectory, DesktopSessions? desktop = null, ContextWindows? windows = null)
	{
		_projectsDirectory = projectsDirectory;
		_desktop = desktop;
		_windows = windows;
	}

	public static string DefaultConfigDirectory()
	{
		var configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
		return string.IsNullOrWhiteSpace(configDirectory)
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
			: configDirectory;
	}

	public static string DefaultProjectsDirectory() => Path.Combine(DefaultConfigDirectory(), "projects");

	/// <summary>Returns the current session reading, and whether it differs from the previous one.</summary>
	public async Task<(UsageSnapshot? Snapshot, bool Changed)> ReadAsync(CancellationToken cancellationToken)
	{
		var sessions = _desktop?.Read() ?? [];
		var focused = sessions.Where(session => !session.IsArchived).MaxBy(session => session.FocusedAt);
		var file = FindTranscript("*");
		if (focused is not null)
		{
			// A newer transcript the desktop app has no record of was written by a terminal or an editor.
			if (file is not null
				&& file.LastWriteTimeUtc > focused.FocusedAt.UtcDateTime
				&& !sessions.Any(session => session.Id == Path.GetFileNameWithoutExtension(file.Name)))
			{
				focused = null;
			}
			else
			{
				file = FindTranscript(focused.Id);
			}
		}

		if (file is null && focused is null)
		{
			return (_last, false);
		}

		if (file is not null && (file.FullName != _lastFile || file.LastWriteTimeUtc != _lastWrite))
		{
			var parsed = await ParseFileAsync(file, cancellationToken).ConfigureAwait(false);
			// A half written line must not blank the conversation that is already on screen.
			_parsed = parsed ?? (file.FullName == _lastFile ? _parsed : null);
			_lastFile = file.FullName;
			_lastWrite = file.LastWriteTimeUtc;
		}

		var snapshot = Describe(file is null ? null : _parsed, focused);
		var changed = snapshot != _last;
		_last = snapshot;
		return (snapshot, changed);
	}

	/// <summary>A conversation without an answer yet shows no tokens, never those of another conversation.</summary>
	private UsageSnapshot? Describe(UsageSnapshot? parsed, DesktopSession? focused)
	{
		var session = parsed?.Session;
		if (session is null)
		{
			return focused is null
				? null
				: new UsageSnapshot(null, null, focused.FocusedAt, UsageSource.Transcript, new SessionInfo(
					ModelNames.Display(focused.Model), ModelNames.FolderName(focused.Directory), null));
		}

		var modelId = focused?.Model ?? session.ModelId;
		return parsed! with
		{
			Session = session with
			{
				Model = ModelNames.Display(modelId),
				ModelId = modelId,
				Window = session.ContextTokens is { } tokens ? _windows?.Resolve(modelId, session.Directory, tokens) : null,
			},
		};
	}

	private FileInfo? FindTranscript(string name)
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
				.SelectMany(project => project.EnumerateFiles(name + ".jsonl"))
				.MaxBy(file => file.LastWriteTimeUtc);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
		{
			return null;
		}
	}

	/// <summary>Reads further back only when large tool results pushed the last answer out of the short tail.</summary>
	private static async Task<UsageSnapshot?> ParseFileAsync(FileInfo file, CancellationToken cancellationToken)
	{
		var writtenAt = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
		try
		{
			var snapshot = ParseLastAnswer(await ReadTailAsync(file.FullName, TailBytes, cancellationToken).ConfigureAwait(false), writtenAt);
			return snapshot is null && file.Length > TailBytes
				? ParseLastAnswer(await ReadTailAsync(file.FullName, LongTailBytes, cancellationToken).ConfigureAwait(false), writtenAt)
				: snapshot;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static async Task<string> ReadTailAsync(string path, int tailBytes, CancellationToken cancellationToken)
	{
		await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
		var start = Math.Max(0, stream.Length - tailBytes);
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
		long? compactedTokens = null;
		for (var i = lines.Length - 1; i >= 0; i--)
		{
			var line = lines[i];
			// After a compaction the last answer still counts the old, long conversation.
			if (compactedTokens is null && line.Contains("\"compact_boundary\"", StringComparison.Ordinal))
			{
				compactedTokens = ParseCompaction(line);
			}

			if (!line.Contains("\"assistant\"", StringComparison.Ordinal) || !line.Contains("\"usage\"", StringComparison.Ordinal))
			{
				continue;
			}

			var session = ParseLine(line);
			if (session is not null)
			{
				return new UsageSnapshot(null, null, writtenAt, UsageSource.Transcript,
					session with { ContextTokens = compactedTokens ?? session.ContextTokens });
			}
		}

		return null;
	}

	private static long? ParseCompaction(string line)
	{
		try
		{
			using var document = JsonDocument.Parse(line);
			var root = document.RootElement;
			return root.ValueKind == JsonValueKind.Object
				&& IsString(root, "subtype", "compact_boundary")
				&& root.TryGetProperty("compactMetadata", out var compaction)
				&& compaction.ValueKind == JsonValueKind.Object
				&& Count(compaction, "postTokens") is > 0 and var tokens
					? tokens
					: null;
		}
		catch (JsonException)
		{
			return null;
		}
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

			return new SessionInfo(ModelNames.Display(model), ModelNames.FolderName(cwd), tokens, ModelId: model, Directory: cwd);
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

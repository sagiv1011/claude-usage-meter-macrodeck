using System.Text.Json;

namespace UsageMeter.Usage;

/// <summary>Where the Claude desktop app keeps its data.</summary>
public static class ClaudeDesktop
{
	/// <summary>
	/// <c>%LOCALAPPDATA%\Claude-Data\claude_*</c> for the Microsoft Store package, <c>%APPDATA%\Claude</c> for the
	/// installer build, <c>~/Library/Application Support/Claude</c> on macOS, <c>~/.config/Claude</c> (or
	/// <c>XDG_CONFIG_HOME</c>) on Linux.
	/// </summary>
	public static IReadOnlyList<string> DataRoots()
	{
		var roots = new List<string>();
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		if (OperatingSystem.IsWindows())
		{
			var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			var storeData = Path.Combine(localAppData, "Claude-Data");
			if (Directory.Exists(storeData))
			{
				roots.AddRange(Directory.EnumerateDirectories(storeData, "claude_*"));
			}

			roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));
			roots.Add(Path.Combine(localAppData, "Claude"));
		}
		else if (OperatingSystem.IsMacOS())
		{
			roots.Add(Path.Combine(home, "Library", "Application Support", "Claude"));
		}
		else
		{
			roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Claude"));
		}

		return roots;
	}
}

/// <summary>What the desktop app records about one Code tab conversation.</summary>
/// <param name="Id">The Claude Code session id, which is also the transcript's file name.</param>
/// <param name="Model">The model selected for the conversation.</param>
/// <param name="FocusedAt">When the user last had the conversation in front of them.</param>
public sealed record DesktopSession(string Id, string? Model, string? Directory, DateTimeOffset FocusedAt, bool IsArchived);

/// <summary>
/// Reads the desktop app's conversation records. Only the session id, model, folder, focus time and archived
/// flag are taken. A record is parsed again only when its file changes.
/// </summary>
public sealed class DesktopSessions
{
	private static readonly EnumerationOptions Recurse = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

	private readonly Func<IReadOnlyList<string>> _roots;
	private readonly Dictionary<string, (DateTime Written, DesktopSession? Session)> _cache = [];

	public DesktopSessions(Func<IReadOnlyList<string>> roots) => _roots = roots;

	public IReadOnlyList<DesktopSession> Read()
	{
		var sessions = new List<DesktopSession>();
		try
		{
			foreach (var root in _roots())
			{
				var directory = new DirectoryInfo(Path.Combine(root, "claude-code-sessions"));
				if (!directory.Exists)
				{
					continue;
				}

				foreach (var file in directory.EnumerateFiles("*.json", Recurse))
				{
					if (!_cache.TryGetValue(file.FullName, out var entry) || entry.Written != file.LastWriteTimeUtc)
					{
						var parsed = ReadFile(file.FullName);
						// A record caught mid-write keeps its previous content and is read again next time.
						entry = parsed is null ? (default, entry.Session) : (file.LastWriteTimeUtc, parsed);
						_cache[file.FullName] = entry;
					}

					if (entry.Session is { } session)
					{
						sessions.Add(session);
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// The app can remove a folder while it is being listed. The next poll reads it again.
		}

		return sessions;
	}

	private static DesktopSession? ReadFile(string path)
	{
		try
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var document = JsonDocument.Parse(stream);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| Text(root, "cliSessionId") is not { } id
				|| !root.TryGetProperty("lastFocusedAt", out var focused)
				|| focused.ValueKind != JsonValueKind.Number
				|| !focused.TryGetInt64(out var milliseconds))
			{
				return null;
			}

			return new DesktopSession(
				id,
				Text(root, "model"),
				Text(root, "cwd"),
				DateTimeOffset.FromUnixTimeMilliseconds(milliseconds),
				root.TryGetProperty("isArchived", out var archived) && archived.ValueKind == JsonValueKind.True);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentOutOfRangeException)
		{
			return null;
		}
	}

	private static string? Text(JsonElement element, string name) =>
		element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

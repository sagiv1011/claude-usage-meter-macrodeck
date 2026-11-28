namespace UsageMeter.Usage;

public enum UsageFileStatus
{
	Missing,
	Unchanged,
	Changed,
}

public readonly record struct UsageFile(UsageFileStatus Status, ReadOnlyMemory<byte> Content, DateTimeOffset? LastWriteTime);

public interface IUsageFileReader
{
	string Path { get; }

	Task<UsageFile> ReadIfChangedAsync(DateTimeOffset? knownWriteTime, CancellationToken cancellationToken);
}

public static class ClaudeConfigLocator
{
	/// <summary>
	/// Claude Code keeps <c>.claude.json</c> in the home folder, or inside <c>CLAUDE_CONFIG_DIR</c> when that
	/// variable is set.
	/// </summary>
	public static string ConfigFilePath()
	{
		var configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
		var directory = string.IsNullOrWhiteSpace(configDirectory)
			? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
			: configDirectory;
		return System.IO.Path.Combine(directory, ".claude.json");
	}
}

/// <summary>Reads a file another program rewrites while it runs, without locking it.</summary>
public sealed class SharedFileReader : IUsageFileReader
{
	public SharedFileReader(string path) => Path = path;

	public string Path { get; }

	public async Task<UsageFile> ReadIfChangedAsync(DateTimeOffset? knownWriteTime, CancellationToken cancellationToken)
	{
		try
		{
			var info = new FileInfo(Path);
			if (!info.Exists)
			{
				return new UsageFile(UsageFileStatus.Missing, default, null);
			}

			var writeTime = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
			if (writeTime == knownWriteTime)
			{
				return new UsageFile(UsageFileStatus.Unchanged, default, writeTime);
			}

			await using var stream = new FileStream(
				Path,
				FileMode.Open,
				FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete,
				bufferSize: 81920,
				useAsync: true);
			using var buffer = new MemoryStream();
			await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
			return new UsageFile(UsageFileStatus.Changed, buffer.ToArray(), writeTime);
		}
		catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
		{
			return new UsageFile(UsageFileStatus.Missing, default, null);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new UsageFile(UsageFileStatus.Unchanged, default, knownWriteTime);
		}
	}
}

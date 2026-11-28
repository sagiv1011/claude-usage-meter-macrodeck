using Microsoft.Extensions.Hosting;
using Serilog;

namespace UsageMeter.Usage;

/// <summary>
/// Polls what Claude Code keeps on disk and holds the latest reading: the usage limits from its usage cache,
/// and context, model and project from the newest conversation transcript. Read-only: it never writes to
/// either, starts no process and makes no network call.
/// </summary>
public sealed class UsageMonitor : BackgroundService
{
	public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

	/// <summary>Readings older than this are shown as not current.</summary>
	public static readonly TimeSpan MaxFreshAge = TimeSpan.FromMinutes(10);

	private readonly IUsageFileReader _cacheReader;
	private readonly TranscriptReader? _transcripts;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private UsageSnapshot? _cache;
	private UsageSnapshot? _transcript;
	private DateTimeOffset? _cacheWriteTime;
	private bool _missingLogged;

	public UsageMonitor(IUsageFileReader cacheReader, TimeProvider time, ILogger logger, TranscriptReader? transcripts = null)
	{
		_cacheReader = cacheReader;
		_transcripts = transcripts;
		_time = time;
		_logger = logger.ForContext<UsageMonitor>();
	}

	public UsageSnapshot? Current { get; private set; }

	public DateTimeOffset Now => _time.GetUtcNow();

	/// <summary>When Claude Code last refreshed its usage cache, for deciding whether an automatic refresh is due.</summary>
	public DateTimeOffset? CacheFetchedAt => _cache?.FetchedAt;

	/// <summary>True while Claude Code is fetching fresh usage on the plugin's request.</summary>
	public bool IsRefreshing { get; private set; }

	/// <summary>Raised after every poll, also when nothing changed, so relative times can advance.</summary>
	public event EventHandler? Polled;

	/// <summary>Marks a refresh as running or finished and re-reads the files, so tiles show it at once.</summary>
	public async Task SetRefreshingAsync(bool refreshing)
	{
		IsRefreshing = refreshing;
		await PollAsync(CancellationToken.None).ConfigureAwait(false);
	}

	public async Task PollAsync(CancellationToken cancellationToken)
	{
		var changed = await PollCacheAsync(cancellationToken).ConfigureAwait(false);
		if (_transcripts is not null)
		{
			var (transcript, transcriptChanged) = await _transcripts.ReadAsync(cancellationToken).ConfigureAwait(false);
			_transcript = transcript;
			changed |= transcriptChanged;
		}

		if (changed)
		{
			Current = Merge(_cache, _transcript);
		}

		Polled?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Limits come from the usage cache; the session (context, model, project) from the newest transcript.</summary>
	public static UsageSnapshot? Merge(UsageSnapshot? cache, UsageSnapshot? transcript)
	{
		if (cache is null)
		{
			return transcript;
		}

		return cache with { Session = transcript?.Session };
	}

	private async Task<bool> PollCacheAsync(CancellationToken cancellationToken)
	{
		var file = await _cacheReader.ReadIfChangedAsync(_cacheWriteTime, cancellationToken).ConfigureAwait(false);
		switch (file.Status)
		{
			case UsageFileStatus.Missing:
				if (!_missingLogged)
				{
					_logger.Information("Claude Code usage cache not found at {Path}", _cacheReader.Path);
					_missingLogged = true;
				}

				return false;
			case UsageFileStatus.Changed:
				_missingLogged = false;
				var snapshot = ClaudeCacheParser.Parse(file.Content);
				if (snapshot is null)
				{
					// Possibly half written. Not remembering the write time makes the next poll read it again.
					return false;
				}

				_cacheWriteTime = file.LastWriteTime;
				_cache = snapshot;
				return true;
			default:
				return false;
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using var timer = new PeriodicTimer(PollInterval, _time);
		do
		{
			try
			{
				await PollAsync(stoppingToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_logger.Warning(ex, "Reading the Claude usage files failed");
			}
		}
		while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
	}
}

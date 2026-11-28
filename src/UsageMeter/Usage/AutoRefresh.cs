using Microsoft.Extensions.Hosting;
using Serilog;

namespace UsageMeter.Usage;

/// <summary>
/// Keeps the limits current without the user pressing anything: while at least one usage tile is on screen,
/// it asks Claude Code for fresh usage whenever the cached reading is older than the shortest interval any
/// open tile asks for. No tile open, or every open tile set to Off, means no refreshes at all.
/// </summary>
public sealed class AutoRefreshScheduler : BackgroundService
{
	private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

	private readonly UsageMonitor _monitor;
	private readonly UsageRefresher _refresher;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private readonly Lock _lock = new();
	private readonly List<Registration> _registrations = [];
	private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;

	public AutoRefreshScheduler(UsageMonitor monitor, UsageRefresher refresher, TimeProvider time, ILogger logger)
	{
		_monitor = monitor;
		_refresher = refresher;
		_time = time;
		_logger = logger.ForContext<AutoRefreshScheduler>();
	}

	/// <summary>Registers an open tile's interval; disposing the result removes it when the tile closes.</summary>
	public IDisposable Register(double minutes)
	{
		var registration = new Registration(this, minutes);
		lock (_lock)
		{
			_registrations.Add(registration);
		}

		return registration;
	}

	public TimeSpan? ActiveInterval
	{
		get
		{
			lock (_lock)
			{
				var minutes = _registrations.Where(r => r.Minutes > 0).Select(r => r.Minutes).DefaultIfEmpty(0).Min();
				return minutes > 0 ? TimeSpan.FromMinutes(minutes) : null;
			}
		}
	}

	/// <summary>True when a refresh is due now; exposed for tests.</summary>
	public bool IsDue()
	{
		if (ActiveInterval is not { } interval)
		{
			return false;
		}

		var now = _time.GetUtcNow();
		var dataAge = _monitor.CacheFetchedAt is { } fetchedAt ? now - fetchedAt : TimeSpan.MaxValue;
		return dataAge >= interval && now - _lastAttempt >= interval;
	}

	public async Task CheckAsync(CancellationToken cancellationToken)
	{
		if (!IsDue())
		{
			return;
		}

		_lastAttempt = _time.GetUtcNow();
		var outcome = await _refresher.RefreshAsync(cancellationToken).ConfigureAwait(false);
		if (outcome is RefreshOutcome.ClaudeNotFound or RefreshOutcome.Failed)
		{
			_logger.Information("Automatic usage refresh did not succeed: {Outcome}", outcome);
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		using var timer = new PeriodicTimer(CheckInterval, _time);
		while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
		{
			try
			{
				await CheckAsync(stoppingToken).ConfigureAwait(false);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				_logger.Warning(ex, "Automatic usage refresh failed");
			}
		}
	}

	private void Remove(Registration registration)
	{
		lock (_lock)
		{
			_registrations.Remove(registration);
		}
	}

	private sealed class Registration : IDisposable
	{
		private readonly AutoRefreshScheduler _owner;
		private bool _disposed;

		public Registration(AutoRefreshScheduler owner, double minutes)
		{
			_owner = owner;
			Minutes = minutes;
		}

		public double Minutes { get; }

		public void Dispose()
		{
			if (!_disposed)
			{
				_disposed = true;
				_owner.Remove(this);
			}
		}
	}
}

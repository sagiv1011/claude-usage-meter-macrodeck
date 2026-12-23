using System.Globalization;
using MacroDeck.Plugin.Testing;
using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class TranscriptReaderTests
{
	private static readonly DateTimeOffset WrittenAt = DateTimeOffset.Parse("2026-11-26T12:00:00Z", CultureInfo.InvariantCulture);

	private const string Answer = """{"type":"assistant","isSidechain":false,"cwd":"C:\\work\\sample-project\\plugin","message":{"model":"claude-opus-5-5","usage":{"input_tokens":2,"cache_creation_input_tokens":837,"cache_read_input_tokens":499820,"output_tokens":1217}}}""";
	private const string SubagentAnswer = """{"type":"assistant","isSidechain":true,"cwd":"/x","message":{"model":"claude-haiku-5-5","usage":{"input_tokens":100,"output_tokens":1}}}""";
	private const string UserLine = """{"type":"user","message":{"role":"user","content":"hello usage"}}""";

	[Test]
	public void The_last_main_answer_gives_tokens_model_and_folder()
	{
		var tail = string.Join('\n', Answer, UserLine, SubagentAnswer, "{\"type\":\"assist");

		var snapshot = TranscriptReader.ParseLastAnswer(tail, WrittenAt)!;

		Assert.That(snapshot.Source, Is.EqualTo(UsageSource.Transcript));
		Assert.That(snapshot.Session!.ContextTokens, Is.EqualTo(500_659));
		Assert.That(snapshot.Session.Model, Is.EqualTo("Opus 5.5"));
		Assert.That(snapshot.Session.Project, Is.EqualTo("plugin"));
	}

	[Test]
	public void A_transcript_without_answers_gives_nothing()
	{
		Assert.That(TranscriptReader.ParseLastAnswer(UserLine, WrittenAt), Is.Null);
	}

	[TestCase("claude-opus-5-5", "Opus 5.5")]
	[TestCase("claude-sonnet-4-5-20250929[1m]", "Sonnet 4.5")]
	[TestCase("claude-haiku-5-5", "Haiku 5.5")]
	[TestCase("claude-fable-5-2", "Fable 5.2")]
	public void Model_ids_become_short_names(string id, string expected)
	{
		Assert.That(ModelNames.Display(id), Is.EqualTo(expected));
	}

	[Test]
	public async Task The_reader_picks_the_newest_transcript_and_rereads_only_on_change()
	{
		var root = Directory.CreateTempSubdirectory("usage-meter-projects-").FullName;
		try
		{
			var older = Path.Combine(root, "a", "old.jsonl");
			var newer = Path.Combine(root, "b", "new.jsonl");
			Directory.CreateDirectory(Path.GetDirectoryName(older)!);
			Directory.CreateDirectory(Path.GetDirectoryName(newer)!);
			await File.WriteAllTextAsync(older, SubagentAnswer.Replace("true", "false", StringComparison.Ordinal));
			File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-1));
			await File.WriteAllTextAsync(newer, Answer + "\n");

			var reader = new TranscriptReader(root);
			var (first, changed) = await reader.ReadAsync(CancellationToken.None);
			var (_, changedAgain) = await reader.ReadAsync(CancellationToken.None);

			Assert.That(changed, Is.True);
			Assert.That(first!.Session!.Model, Is.EqualTo("Opus 5.5"));
			Assert.That(changedAgain, Is.False);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[Test]
	[Explicit("Reads the developer's real transcripts; run by hand.")]
	public async Task Reads_the_local_latest_conversation()
	{
		var reader = new TranscriptReader(
			TranscriptReader.DefaultProjectsDirectory(),
			new DesktopSessions(ClaudeDesktop.DataRoots),
			new ContextWindows(TranscriptReader.DefaultConfigDirectory()));
		var (snapshot, _) = await reader.ReadAsync(CancellationToken.None);
		var display = UsageDisplay.From(snapshot, DateTimeOffset.UtcNow, UsageMonitor.MaxFreshAge);
		TestContext.Out.WriteLine($"model {display.Model}, project {display.Project}, context {display.Context.PercentText} ({display.Context.Detail})");
		Assert.That(snapshot, Is.Not.Null);
	}
}

[TestFixture]
public sealed class ContextWindowTests
{
	private static SessionInfo Tokens(long tokens) => new("Opus 5.5", "p", tokens);

	[TestCase(70_000, "35%", "70k/200k")]
	[TestCase(500_659, "50%", "501k/1M")]
	public void Auto_picks_the_smallest_window_that_fits(long tokens, string percent, string detail)
	{
		var meter = WindowDisplay.FromContext(Tokens(tokens));

		Assert.That(meter.PercentText, Is.EqualTo(percent));
		Assert.That(meter.Detail, Is.EqualTo(detail));
	}

	[Test]
	public void A_chosen_window_overrides_auto()
	{
		var meter = WindowDisplay.FromContext(Tokens(70_000), 1_000_000);

		Assert.That(meter.PercentText, Is.EqualTo("7%"));
	}

	[Test]
	public void A_conversation_larger_than_a_fixed_window_shows_its_real_share()
	{
		var meter = WindowDisplay.FromContext(Tokens(620_000), 200_000);

		Assert.That(meter.PercentText, Is.EqualTo("310%"));
		Assert.That(meter.Level, Is.EqualTo(1));
	}

	[Test]
	public void Limits_come_from_the_cache_and_the_session_from_the_transcript()
	{
		var t0 = DateTimeOffset.Parse("2026-11-26T12:00:00Z", CultureInfo.InvariantCulture);
		var transcript = new UsageSnapshot(null, null, t0.AddMinutes(1), UsageSource.Transcript, Tokens(20));
		var cache = new UsageSnapshot(new UsageWindow(5, null), null, t0.AddHours(-1), UsageSource.ClaudeCodeCache);

		var merged = UsageMonitor.Merge(cache, transcript)!;

		Assert.That(merged.FiveHour!.Percent, Is.EqualTo(5));
		Assert.That(merged.Session!.ContextTokens, Is.EqualTo(20));
	}
}

[TestFixture]
public sealed class AutoRefreshTests
{
	private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-11-26T12:00:00Z", CultureInfo.InvariantCulture);

	private static (AutoRefreshScheduler Scheduler, ManualTimeProvider Clock) Create(DateTimeOffset cacheFetchedAt)
	{
		var clock = new ManualTimeProvider(T0);
		var monitor = new UsageMonitor(
			new FakeUsageFileReader(CacheJson.With(cacheFetchedAt, 10, 20)),
			clock,
			Serilog.Core.Logger.None);
		monitor.PollAsync(CancellationToken.None).GetAwaiter().GetResult();
		var refresher = new UsageRefresher(monitor, () => null, Serilog.Core.Logger.None);
		return (new AutoRefreshScheduler(monitor, refresher, clock, Serilog.Core.Logger.None), clock);
	}

	[Test]
	public void Nothing_is_due_while_no_tile_is_open()
	{
		var (scheduler, _) = Create(T0.AddHours(-3));

		Assert.That(scheduler.IsDue(), Is.False);
	}

	[Test]
	public void The_shortest_interval_of_the_open_tiles_decides_and_off_tiles_do_not_count()
	{
		var (scheduler, clock) = Create(T0.AddMinutes(-3));
		using var off = scheduler.Register(0);
		using var tenMinutes = scheduler.Register(10);
		using var twoMinutes = scheduler.Register(2);

		Assert.That(scheduler.ActiveInterval, Is.EqualTo(TimeSpan.FromMinutes(2)));
		Assert.That(scheduler.IsDue(), Is.True);

		twoMinutes.Dispose();
		Assert.That(scheduler.IsDue(), Is.False, "3-minute-old data is fresh enough for a 10-minute tile");

		clock.Advance(TimeSpan.FromMinutes(8));
		Assert.That(scheduler.IsDue(), Is.True);
	}

	[Test]
	public void A_half_minute_interval_is_due_after_thirty_seconds()
	{
		var (scheduler, clock) = Create(T0.AddSeconds(-20));
		using var tile = scheduler.Register(0.5);

		Assert.That(scheduler.ActiveInterval, Is.EqualTo(TimeSpan.FromSeconds(30)));
		Assert.That(scheduler.IsDue(), Is.False);

		clock.Advance(TimeSpan.FromSeconds(10));
		Assert.That(scheduler.IsDue(), Is.True);
	}

	[Test]
	public async Task A_failed_attempt_is_not_retried_before_the_interval()
	{
		var (scheduler, clock) = Create(T0.AddHours(-1));
		using var tile = scheduler.Register(5);

		await scheduler.CheckAsync(CancellationToken.None);
		Assert.That(scheduler.IsDue(), Is.False);

		clock.Advance(TimeSpan.FromMinutes(5));
		Assert.That(scheduler.IsDue(), Is.True);
	}
}

[TestFixture]
public sealed class DesktopRefreshCheck
{
	[Test]
	[Explicit("Runs the desktop app's Claude Code /usage on the developer's machine; run by hand.")]
	public async Task Refresh_through_the_desktop_app_updates_the_cache()
	{
		var monitor = new UsageMonitor(new SharedFileReader(ClaudeConfigLocator.ConfigFilePath()), TimeProvider.System, Serilog.Core.Logger.None);
		await monitor.PollAsync(CancellationToken.None);
		var before = monitor.CacheFetchedAt;
		using var refresher = new UsageRefresher(monitor, Serilog.Core.Logger.None);

		var outcome = await refresher.RefreshAsync(CancellationToken.None);

		TestContext.Out.WriteLine($"claude: {ClaudeCliLocator.Find()} outcome: {outcome} before: {before:O} after: {monitor.CacheFetchedAt:O}");
		Assert.That(outcome, Is.EqualTo(RefreshOutcome.Refreshed));
		Assert.That(monitor.CacheFetchedAt, Is.GreaterThan(before!.Value));
	}
}

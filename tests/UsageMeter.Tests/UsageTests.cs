using System.Globalization;
using System.Text;
using MacroDeck.Plugin.Testing;
using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

internal static class CacheJson
{
	public static string With(DateTimeOffset fetchedAt, double fiveHour, double sevenDay,
		string fiveHourReset = "2026-11-26T12:00:00.349080+00:00", string sevenDayReset = "2026-11-28T13:00:00.349100+00:00") =>
		string.Create(CultureInfo.InvariantCulture, $$"""
		{
		  "numStartups": 3,
		  "projects": { "d:/x": {}, "D:/x": {} },
		  "cachedUsageUtilization": {
		    "fetchedAtMs": {{fetchedAt.ToUnixTimeMilliseconds()}},
		    "utilization": {
		      "five_hour": { "utilization": {{fiveHour}}, "resets_at": "{{fiveHourReset}}", "limit_dollars": null },
		      "seven_day": { "utilization": {{sevenDay}}, "resets_at": "{{sevenDayReset}}" }
		    }
		  }
		}
		""");
}

internal sealed class FakeUsageFileReader : IUsageFileReader
{
	private readonly DateTimeOffset _firstWrite;
	private string? _content;
	private int _version;

	public FakeUsageFileReader(string? content, DateTimeOffset? writtenAt = null)
	{
		_content = content;
		_firstWrite = writtenAt ?? DateTimeOffset.UnixEpoch;
	}

	public string Path => "fake/.claude.json";

	public void Write(string? content)
	{
		_content = content;
		_version++;
	}

	public Task<UsageFile> ReadIfChangedAsync(DateTimeOffset? knownWriteTime, CancellationToken cancellationToken)
	{
		if (_content is null)
		{
			return Task.FromResult(new UsageFile(UsageFileStatus.Missing, default, null));
		}

		var writeTime = _firstWrite.AddSeconds(_version);
		return Task.FromResult(writeTime == knownWriteTime
			? new UsageFile(UsageFileStatus.Unchanged, default, writeTime)
			: new UsageFile(UsageFileStatus.Changed, Encoding.UTF8.GetBytes(_content), writeTime));
	}
}

[TestFixture]
public sealed class ClaudeCacheParserTests
{
	private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T10:00:00Z", CultureInfo.InvariantCulture);

	private static UsageSnapshot? Parse(string json) => ClaudeCacheParser.Parse(Encoding.UTF8.GetBytes(json));

	[Test]
	public void Reads_both_windows_even_with_keys_that_differ_only_by_case()
	{
		var snapshot = Parse(CacheJson.With(Now, 30, 22));

		Assert.That(snapshot, Is.Not.Null);
		Assert.That(snapshot!.FiveHour!.Percent, Is.EqualTo(30));
		Assert.That(snapshot.SevenDay!.Percent, Is.EqualTo(22));
		Assert.That(snapshot.FiveHour.ResetsAt, Is.EqualTo(DateTimeOffset.Parse("2026-11-26T12:00:00.349080Z", CultureInfo.InvariantCulture)));
		Assert.That(snapshot.FetchedAt, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(Now.ToUnixTimeMilliseconds())));
	}

	[TestCase("{}")]
	[TestCase("""{"cachedUsageUtilization": null}""")]
	[TestCase("""{"cachedUsageUtilization": {"fetchedAtMs": 1}}""")]
	[TestCase("""{"cachedUsageUtilization": {"fetchedAtMs": 1, "utilization": {}}}""")]
	[TestCase("""{"cachedUsageUtilization": {"fetchedAtMs": "x", "utilization": {"five_hour": {"utilization": 3}}}}""")]
	[TestCase("{\"cachedUsageUtilization\": {\"fetched")]
	[TestCase("not json")]
	[TestCase("[]")]
	public void Returns_null_for_missing_or_unexpected_data(string json)
	{
		Assert.That(Parse(json), Is.Null);
	}

	[Test]
	public void Keeps_one_window_when_the_other_is_missing()
	{
		var snapshot = Parse("""{"cachedUsageUtilization": {"fetchedAtMs": 1795525721950, "utilization": {"seven_day": {"utilization": 5}}}}""");

		Assert.That(snapshot!.FiveHour, Is.Null);
		Assert.That(snapshot.SevenDay!.ResetsAt, Is.Null);
	}
}

[TestFixture]
public sealed class UsageDisplayTests
{
	private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T10:00:00Z", CultureInfo.InvariantCulture);

	[Test]
	public void A_fresh_reading_is_current_and_formatted()
	{
		var snapshot = new UsageSnapshot(
			new UsageWindow(30.5, Now.AddHours(2).AddMinutes(30)),
			new UsageWindow(22, Now.AddDays(3).AddHours(4)),
			Now.AddMinutes(-3),
			UsageSource.ClaudeCodeCache);

		var display = UsageDisplay.From(snapshot, Now, UsageMonitor.MaxFreshAge);

		Assert.That(display.IsCurrent, Is.True);
		Assert.That(display.FiveHour.PercentText, Is.EqualTo("31%"));
		Assert.That(display.FiveHour.Detail, Is.EqualTo("2h 30m"));
		Assert.That(display.SevenDay.Detail, Is.EqualTo("3d 4h"));
		Assert.That(display.AgeText, Is.EqualTo("3m"));
	}

	[Test]
	public void An_old_reading_is_not_current()
	{
		var snapshot = new UsageSnapshot(new UsageWindow(30, null), null, Now.AddHours(-5), UsageSource.ClaudeCodeCache);

		var display = UsageDisplay.From(snapshot, Now, UsageMonitor.MaxFreshAge);

		Assert.That(display.IsCurrent, Is.False);
		Assert.That(display.AgeText, Is.EqualTo("5h 0m"));
		Assert.That(display.FiveHour.Detail, Is.EqualTo("--"));
		Assert.That(display.SevenDay.HasValue, Is.False);
	}

	[Test]
	public void A_window_past_its_reset_shows_zero()
	{
		var snapshot = new UsageSnapshot(new UsageWindow(95, Now.AddMinutes(-1)), null, Now.AddHours(-6), UsageSource.ClaudeCodeCache);

		var display = UsageDisplay.From(snapshot, Now, UsageMonitor.MaxFreshAge);

		Assert.That(display.FiveHour.Percent, Is.Zero);
		Assert.That(display.FiveHour.Detail, Is.EqualTo("0m"));
	}

	[TestCase(0, "0m")]
	[TestCase(59, "59m")]
	[TestCase(61, "1h 1m")]
	[TestCase(60 * 24 + 61, "1d 1h")]
	[TestCase(-5, "0m")]
	public void Durations_are_compact(int minutes, string expected)
	{
		Assert.That(UsageFormat.Duration(TimeSpan.FromMinutes(minutes)), Is.EqualTo(expected));
	}
}

[TestFixture]
public sealed class UsageMonitorTests
{
	[Test]
	public async Task A_half_written_file_keeps_the_last_good_reading_and_is_read_again()
	{
		var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-26T10:00:00Z", CultureInfo.InvariantCulture));
		var reader = new FakeUsageFileReader(CacheJson.With(clock.GetUtcNow(), 10, 20));
		var monitor = new UsageMonitor(reader, clock, Serilog.Core.Logger.None);

		await monitor.PollAsync(CancellationToken.None);
		reader.Write("{\"cachedUsageUtilization\": {");
		await monitor.PollAsync(CancellationToken.None);

		Assert.That(monitor.Current!.FiveHour!.Percent, Is.EqualTo(10));

		reader.Write(CacheJson.With(clock.GetUtcNow(), 40, 20));
		await monitor.PollAsync(CancellationToken.None);

		Assert.That(monitor.Current!.FiveHour!.Percent, Is.EqualTo(40));
	}

	[Test]
	public async Task The_display_state_follows_each_poll()
	{
		var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-26T10:00:00Z", CultureInfo.InvariantCulture));
		var reader = new FakeUsageFileReader(CacheJson.With(clock.GetUtcNow(), 10, 20));
		var monitor = new UsageMonitor(reader, clock, Serilog.Core.Logger.None);
		using var display = new UsageDisplayState(monitor);

		await monitor.PollAsync(CancellationToken.None);
		Assert.That(display.Current.IsCurrent, Is.True);

		clock.Advance(TimeSpan.FromMinutes(11));
		await monitor.PollAsync(CancellationToken.None);

		Assert.That(display.Current.IsCurrent, Is.False);
		Assert.That(display.Current.AgeText, Is.EqualTo("11m"));
	}
}

[TestFixture]
public sealed class LocalMachineChecks
{
	[Test]
	[Explicit("Reads the developer's real .claude.json; run by hand.")]
	public async Task Reads_the_local_claude_config()
	{
		var reader = new SharedFileReader(ClaudeConfigLocator.ConfigFilePath());
		var file = await reader.ReadIfChangedAsync(null, CancellationToken.None);
		Assume.That(file.Status, Is.EqualTo(UsageFileStatus.Changed), "No .claude.json on this machine");

		var snapshot = ClaudeCacheParser.Parse(file.Content);
		var display = UsageDisplay.From(snapshot, DateTimeOffset.UtcNow, UsageMonitor.MaxFreshAge);

		TestContext.Out.WriteLine($"5h {display.FiveHour.PercentText} reset {display.FiveHour.Detail}; week {display.SevenDay.PercentText} reset {display.SevenDay.Detail}; age {display.AgeText}; current {display.IsCurrent}");
		Assert.That(snapshot, Is.Not.Null);
	}
}

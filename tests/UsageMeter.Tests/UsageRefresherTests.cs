using MacroDeck.Plugin.Testing;
using NUnit.Framework;
using UsageMeter.Usage;

namespace UsageMeter.Tests;

[TestFixture]
public sealed class UsageRefresherTests
{
	[Test]
	public async Task Without_claude_code_the_refresh_reports_it_and_does_not_claim_success()
	{
		var monitor = new UsageMonitor(new FakeUsageFileReader(null), new ManualTimeProvider(), Serilog.Core.Logger.None);
		using var refresher = new UsageRefresher(monitor, () => null, Serilog.Core.Logger.None);

		Assert.That(await refresher.RefreshAsync(CancellationToken.None), Is.EqualTo(RefreshOutcome.ClaudeNotFound));
	}

	[Test]
	[Explicit("Finds Claude Code on the developer's machine; run by hand.")]
	public void Claude_code_is_found_on_this_machine()
	{
		var path = ClaudeCliLocator.Find();
		TestContext.Out.WriteLine(path ?? "(not found)");
		Assert.That(path, Is.Not.Null);
	}
}

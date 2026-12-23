namespace UsageMeter.Usage;

/// <summary>What a tile or variable shows for one meter: a limit window or the context window.</summary>
/// <param name="Detail">The line under the meter: time to reset for a limit, tokens for the context.</param>
public sealed record WindowDisplay(bool HasValue, double Percent, string PercentText, string Detail)
{
	public static readonly WindowDisplay Empty = new(false, 0, "--", "--");

	public double Level => Percent / 100.0;

	public static WindowDisplay From(UsageWindow? window, DateTimeOffset now)
	{
		if (window is null)
		{
			return Empty;
		}

		var percent = window.PercentAt(now);
		var untilReset = window.TimeUntilReset(now);
		return new WindowDisplay(
			true,
			percent,
			UsageFormat.Percent(percent),
			untilReset is { } span ? UsageFormat.Duration(span) : "--");
	}

	/// <summary>Context windows a Claude model can have, used when a conversation's window is unknown.</summary>
	public static readonly long[] KnownWindows = [200_000, 1_000_000];

	/// <param name="windowOverride">A window size the user chose, or null for automatic.</param>
	/// <remarks>
	/// The ring or bar fills at most to 100%, but the text keeps the real share, so a conversation that has
	/// outgrown a fixed window reads as, for example, "310%" instead of a misleading "100%".
	/// </remarks>
	public static WindowDisplay FromContext(SessionInfo? session, long? windowOverride = null)
	{
		if (session?.ContextTokens is not { } tokens)
		{
			return Empty;
		}

		var window = windowOverride ?? session.Window ?? KnownWindows.FirstOrDefault(size => tokens <= size, KnownWindows[^1]);
		var share = tokens * 100.0 / window;
		return new WindowDisplay(
			true,
			Math.Clamp(share, 0, 100),
			UsageFormat.Percent(share),
			UsageFormat.Tokens(tokens) + "/" + UsageFormat.Tokens(window));
	}
}

/// <summary>
/// The display model shared by every tile and variable. A record, so a poll that changes nothing visible
/// compares equal and produces no UI patch.
/// </summary>
public sealed record UsageDisplay(
	bool HasData,
	WindowDisplay FiveHour,
	WindowDisplay SevenDay,
	WindowDisplay Context,
	string AgeText,
	double AgeMinutes,
	bool IsCurrent,
	string? Model,
	string? Project,
	SessionInfo? Session = null,
	bool IsRefreshing = false)
{
	/// <summary>The context meter for a tile that fixed the window size, or the automatic one.</summary>
	public WindowDisplay ContextFor(long? windowOverride) =>
		windowOverride is null ? Context : WindowDisplay.FromContext(Session, windowOverride);

	public static readonly UsageDisplay NoData = new(
		false, WindowDisplay.Empty, WindowDisplay.Empty, WindowDisplay.Empty, "--", 0, false, null, null);

	public static UsageDisplay From(UsageSnapshot? snapshot, DateTimeOffset now, TimeSpan maxFreshAge)
	{
		if (snapshot is null)
		{
			return NoData;
		}

		var age = snapshot.AgeAt(now);
		var session = snapshot.Session;
		return new UsageDisplay(
			snapshot.HasLimits || session is not null,
			WindowDisplay.From(snapshot.FiveHour, now),
			WindowDisplay.From(snapshot.SevenDay, now),
			WindowDisplay.FromContext(session),
			UsageFormat.Duration(age),
			Math.Floor(age.TotalMinutes),
			!snapshot.IsStaleAt(now, maxFreshAge),
			session?.Model,
			session?.Project,
			session);
	}

	public static UsageDisplay Sample { get; } = new(
		true,
		new WindowDisplay(true, 42, "42%", "2h 15m"),
		new WindowDisplay(true, 76, "76%", "3d 4h"),
		new WindowDisplay(true, 35, "35%", "70k/200k"),
		"1m",
		1,
		true,
		"Opus",
		"my-project");
}

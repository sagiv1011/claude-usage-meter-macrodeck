using System.Globalization;

namespace UsageMeter.Usage;

/// <summary>Compact, language-neutral duration and percent texts for small deck tiles.</summary>
public static class UsageFormat
{
	public static string Percent(double percent) =>
		Math.Round(Math.Max(0, percent), MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

	/// <summary>"3d 4h", "2h 30m", "12m", "0m".</summary>
	public static string Duration(TimeSpan span)
	{
		if (span < TimeSpan.Zero)
		{
			span = TimeSpan.Zero;
		}

		var totalMinutes = (long)Math.Floor(span.TotalMinutes);
		var days = totalMinutes / (24 * 60);
		var hours = totalMinutes / 60 % 24;
		var minutes = totalMinutes % 60;
		return days > 0
			? string.Create(CultureInfo.InvariantCulture, $"{days}d {hours}h")
			: hours > 0
				? string.Create(CultureInfo.InvariantCulture, $"{hours}h {minutes}m")
				: string.Create(CultureInfo.InvariantCulture, $"{minutes}m");
	}

	/// <summary>"950", "84k", "1.2M".</summary>
	public static string Tokens(long tokens) =>
		tokens >= 1_000_000
			? (tokens / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M"
			: tokens >= 1_000
				? (tokens / 1_000d).ToString("0", CultureInfo.InvariantCulture) + "k"
				: tokens.ToString(CultureInfo.InvariantCulture);
}

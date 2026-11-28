using System.Globalization;

namespace UsageMeter.Widgets;

/// <summary>The dark theme colours. Gauges and bars take literal <c>#rrggbb</c> colours, not theme roles.</summary>
public static class Palette
{
	public const string Background = "#15171c";
	public const string Track = "#2b2f38";
	public const string Text = "#f2f3f5";
	public const string MutedText = "#9aa0aa";
	public const string Warning = "#f5a524";
	public const string DefaultLevel = "#d97757";

	/// <summary>The colour each text has until the user picks one; also what the colour fields show and reset to.</summary>
	public static string DefaultColor(TileText text) => text switch
	{
		TileText.FiveHourPercent or TileText.SevenDayPercent or TileText.ContextPercent => Text,
		_ => MutedText,
	};

	/// <summary>Blends <paramref name="color"/> toward <paramref name="toward"/>, used to dim readings that are not current.</summary>
	public static string Mix(string color, string toward, double amount)
	{
		if (!TryParse(color, out var from) || !TryParse(toward, out var to))
		{
			return color;
		}

		amount = Math.Clamp(amount, 0, 1);
		var r = (int)Math.Round(from.R + ((to.R - from.R) * amount));
		var g = (int)Math.Round(from.G + ((to.G - from.G) * amount));
		var b = (int)Math.Round(from.B + ((to.B - from.B) * amount));
		return string.Create(CultureInfo.InvariantCulture, $"#{r:x2}{g:x2}{b:x2}");
	}

	private static bool TryParse(string? color, out (int R, int G, int B) rgb)
	{
		rgb = default;
		if (color is null || color.Length < 7 || color[0] != '#')
		{
			return false;
		}

		if (int.TryParse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
			&& int.TryParse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
			&& int.TryParse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
		{
			rgb = (r, g, b);
			return true;
		}

		return false;
	}

	/// <summary>Gauges accept <c>#rrggbb</c> only, so an alpha channel from a threshold colour is dropped.</summary>
	public static string Opaque(string color) => color.Length == 9 && color[0] == '#' ? color[..7] : color;
}

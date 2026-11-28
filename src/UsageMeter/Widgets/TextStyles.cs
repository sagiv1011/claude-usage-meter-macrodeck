using System.Text.Json;

namespace UsageMeter.Widgets;

/// <summary>The texts on the usage tile that the user can style one by one.</summary>
public enum TileText
{
	FiveHourTitle,
	FiveHourPercent,
	FiveHourReset,
	SevenDayTitle,
	SevenDayPercent,
	SevenDayReset,
	ContextTitle,
	ContextPercent,
	ContextDetail,
	Updated,
}

/// <summary>How one text is drawn: size as a percentage of its default, colour and font. Whether it is shown
/// at all is decided by the meter and element switches on the General tab.</summary>
public sealed record TextStyle(double ScalePercent, string? Color, string? FontFaceId)
{
	public const double MinScale = 50;
	public const double MaxScale = 250;
	public const double DefaultScale = 100;

	public static readonly TextStyle Default = new(DefaultScale, null, null);

	public double Scale => Math.Clamp(ScalePercent, MinScale, MaxScale) / 100.0;
}

/// <summary>
/// Stored keys for each text's style. Flat keys (<c>fiveHourPercentSize</c>) keep the schema simple and every
/// field a top-level input id.
/// </summary>
public static class TextStyleKeys
{
	public static string Prefix(TileText text) => text switch
	{
		TileText.FiveHourTitle => "fiveHourTitle",
		TileText.FiveHourPercent => "fiveHourPercent",
		TileText.FiveHourReset => "fiveHourReset",
		TileText.SevenDayTitle => "sevenDayTitle",
		TileText.SevenDayPercent => "sevenDayPercent",
		TileText.SevenDayReset => "sevenDayReset",
		TileText.ContextTitle => "contextTitle",
		TileText.ContextPercent => "contextPercent",
		TileText.ContextDetail => "contextDetail",
		TileText.Updated => "updated",
		_ => throw new ArgumentOutOfRangeException(nameof(text)),
	};

	public static string Size(TileText text) => Prefix(text) + "Size";

	public static string Color(TileText text) => Prefix(text) + "Color";

	public static string Font(TileText text) => Prefix(text) + "Font";

	public static TextStyle Read(JsonElement data, TileText text)
	{

		var scale = data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(Size(text), out var size)
			&& size.ValueKind == JsonValueKind.Number
			&& size.TryGetDouble(out var value)
				? value
				: TextStyle.DefaultScale;

		// A stored colour equal to the default means "follow the default", so a later change of the default
		// colours reaches tiles whose user never picked a colour of their own.
		var color = NonEmpty(UsageWidgetSettings.ReadString(data, Color(text)));
		if (color is not null && string.Equals(color, Palette.DefaultColor(text), StringComparison.OrdinalIgnoreCase))
		{
			color = null;
		}

		return new TextStyle(
			scale,
			color,
			NonEmpty(UsageWidgetSettings.ReadString(data, Font(text))));
	}

	private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>The three texts that belong to each meter.</summary>
public readonly record struct MeterTexts(TileText Title, TileText Percent, TileText Detail)
{
	public static MeterTexts For(Meter meter) => meter switch
	{
		Meter.FiveHour => new(TileText.FiveHourTitle, TileText.FiveHourPercent, TileText.FiveHourReset),
		Meter.SevenDay => new(TileText.SevenDayTitle, TileText.SevenDayPercent, TileText.SevenDayReset),
		Meter.Context => new(TileText.ContextTitle, TileText.ContextPercent, TileText.ContextDetail),
		_ => throw new ArgumentOutOfRangeException(nameof(meter)),
	};
}

using MacroDeck.Localization;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;
using UsageMeter.Usage;

namespace UsageMeter.Widgets;

/// <summary>
/// Builds the usage tile: one ring or bar per meter, with its title, percentage and detail line, and the data
/// age at the bottom. Meters sit side by side or stacked; Auto picks by the tile's shape.
/// </summary>
public static class UsageWidgetView
{
	/// <summary>Tiles at least this much taller than wide stack their meters under Auto.</summary>
	private const double TallAspect = 0.8;

	/// <summary>
	/// Text sizes are shares of the tile's shorter side. On a wide tile the meters get much wider than that
	/// side, so their texts are enlarged by this factor to stay in proportion with the rings and bars.
	/// </summary>
	private const double WideAspect = 1.6;
	private const double WideTextBoost = 1.6;

	private static readonly Meter[] MeterOrder = [Meter.FiveHour, Meter.SevenDay, Meter.Context];

	public static UiElement Build(UsageWidgetSettings settings, UiState<UsageDisplay> display)
	{
		var meters = MeterOrder.Where(settings.Shows).ToList();
		UiElement content = settings.Layout switch
		{
			UsageWidgetLayouts.Vertical => Body("v", settings, display, meters, stacked: true, fill: true, textBoost: 1),
			UsageWidgetLayouts.Horizontal => new UiResponsive
			{
				Key = "layout",
				Fill = true,
				Default = Body("h", settings, display, meters, stacked: false, fill: false, textBoost: 1),
				Variants = [new UiResponsiveVariant { MinAspect = WideAspect, Content = Body("hw", settings, display, meters, stacked: false, fill: false, textBoost: WideTextBoost) }],
			},
			_ => new UiResponsive
			{
				Key = "layout",
				Fill = true,
				Default = Body("h", settings, display, meters, stacked: false, fill: false, textBoost: 1),
				Variants =
				[
					new UiResponsiveVariant { MaxAspect = TallAspect, Content = Body("v", settings, display, meters, stacked: true, fill: false, textBoost: 1) },
					new UiResponsiveVariant { MinAspect = WideAspect, Content = Body("hw", settings, display, meters, stacked: false, fill: false, textBoost: WideTextBoost) },
				],
			},
		};

		return new UiStack
		{
			Key = "usage",
			Direction = UiComponentDirections.Vertical,
			Align = UiComponentAlignments.Center,
			Justify = UiComponentJustify.Center,
			Padding = 0.04,
			Background = settings.BackgroundColor ?? Palette.Background,
			Children = [content],
		};
	}

	/// <param name="fill">False inside the responsive layout, which already gives its chosen child the whole box.</param>
	private static UiStack Body(string prefix, UsageWidgetSettings settings, UiState<UsageDisplay> display, List<Meter> meters, bool stacked, bool fill, double textBoost)
	{
		var cells = meters
			.Select(meter => stacked ? (UiElement)Row(prefix, meter, settings, display) : Column(prefix, meter, settings, display, meters.Count, textBoost))
			.ToList();

		var children = new List<UiElement>
		{
			new UiGrid
			{
				Key = prefix + "-meters",
				Columns = stacked ? 1 : cells.Count,
				Rows = stacked ? cells.Count : 1,
				Gap = 0.025,
				Fill = true,
				Children = cells,
			},
		};

		if (settings.ShowUpdated)
		{
			var style = settings.Text(TileText.Updated);
			children.Add(new UiTextRun
			{
				Key = prefix + "-updated",
				Text = UiText.FromLocalized(() => UpdatedText(display.Value)),
				Size = 0.075 * style.Scale * textBoost,
				MinSize = 0.04,
				MaxLines = 1,
				Align = UiComponentAlignments.Center,
				Color = UiValue.From(() => display.Value.IsCurrent || display.Value.IsRefreshing
					? style.Color ?? Palette.DefaultColor(TileText.Updated)
					: Palette.Warning),
				FontFace = Font(style),
			});
		}

		return new UiStack
		{
			Key = prefix + "-body",
			Direction = UiComponentDirections.Vertical,
			Align = UiComponentAlignments.Center,
			Justify = UiComponentJustify.Center,
			Gap = 0.03,
			Fill = fill ? UiValue.Of(true) : UiValue.None<bool>(),
			Children = children,
		};
	}

	/// <summary>Short on purpose: a one-cell tile has room for about fifteen characters.</summary>
	private static LocalizedString UpdatedText(UsageDisplay display) =>
		display.IsRefreshing
			? Strings.Widget.Usage.Refreshing()
			: display.HasData ? Strings.Widget.Usage.Updated(display.AgeText) : Strings.Widget.Usage.NoData();

	private static UiValue<string> Font(TextStyle style) =>
		style.FontFaceId is { } font ? UiValue.Of(font) : UiValue.None<string>();

	private static string KeyOf(string prefix, Meter meter) => prefix + "-" + meter switch
	{
		Meter.FiveHour => "five-hour",
		Meter.SevenDay => "seven-day",
		_ => "context",
	};

	private static LocalizedString TitleOf(Meter meter) => meter switch
	{
		Meter.FiveHour => Strings.Widget.Usage.FiveHour(),
		Meter.SevenDay => Strings.Widget.Usage.SevenDay(),
		_ => Strings.Widget.Usage.Context(),
	};

	private static Func<UsageDisplay, WindowDisplay> SelectorOf(Meter meter, UsageWidgetSettings settings) => meter switch
	{
		Meter.FiveHour => d => d.FiveHour,
		Meter.SevenDay => d => d.SevenDay,
		_ => d => d.ContextFor(settings.ContextWindow),
	};

	private static Func<string> LevelColorOf(UsageWidgetSettings settings, UiState<UsageDisplay> display, Func<UsageDisplay, WindowDisplay> select) => () =>
	{
		var current = display.Value;
		var color = Palette.Opaque(settings.Thresholds.ColorAt(select(current).Percent) ?? Palette.DefaultLevel);
		return current.IsCurrent ? color : Palette.Mix(color, Palette.Track, 0.55);
	};

	/// <summary>
	/// Base sizes shrink with the number of meters side by side, so every title (and every detail line) has
	/// the same size and still fits; no text is left to shrink on its own.
	/// </summary>
	private static (double Title, double Percent, double Detail) ColumnSizes(int count) => count switch
	{
		1 => (0.1, 0.24, 0.09),
		2 => (0.085, 0.18, 0.08),
		_ => (0.07, 0.13, 0.065),
	};

	private static UiTextRun Text(string key, UiText text, double baseSize, TextStyle style, TileText kind, string align, bool bold = false) =>
		new()
		{
			Key = key,
			Text = text,
			Size = baseSize * style.Scale,
			MinSize = 0.03,
			MaxLines = 1,
			Weight = bold ? UiValue.Of(UiComponentTextWeights.SemiBold) : UiValue.None<string>(),
			Digits = bold ? UiValue.Of(3d) : UiValue.None<double>(),
			Color = style.Color ?? Palette.DefaultColor(kind),
			FontFace = Font(style),
			Align = align,
		};

	private static UiStack Column(string prefix, Meter meter, UsageWidgetSettings settings, UiState<UsageDisplay> display, int count, double textBoost)
	{
		var key = KeyOf(prefix, meter);
		var select = SelectorOf(meter, settings);
		var texts = MeterTexts.For(meter);
		var baseSizes = ColumnSizes(count);
		var sizes = (Title: baseSizes.Title * textBoost, Percent: baseSizes.Percent * textBoost, Detail: baseSizes.Detail * textBoost);
		var levelColor = LevelColorOf(settings, display, select);
		var center = UiComponentAlignments.Center;

		var children = new List<UiElement>();
		if (settings.Shows(TileElement.Titles))
		{
			children.Add(Text(key + "-title", UiText.Of(TitleOf(meter)), sizes.Title, settings.Text(texts.Title), texts.Title, center));
		}

		if (settings.Style == UsageWidgetStyles.Bar)
		{
			if (settings.Shows(TileElement.Percentages))
			{
				children.Add(Text(key + "-percent", UiText.From(() => select(display.Value).PercentText), sizes.Percent, settings.Text(texts.Percent), texts.Percent, center, bold: true));
			}

			children.Add(Bar(key, display, select, levelColor));
		}
		else
		{
			children.Add(Ring(key, display, select, levelColor, settings.Text(texts.Percent), texts.Percent, settings.Shows(TileElement.Percentages)));
		}

		if (settings.Shows(TileElement.Details))
		{
			children.Add(Text(key + "-detail", UiText.From(() => select(display.Value).Detail), sizes.Detail, settings.Text(texts.Detail), texts.Detail, center));
		}

		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Vertical,
			Align = center,
			Justify = UiComponentJustify.Center,
			Gap = 0.015,
			Children = children,
		};
	}

	/// <summary>A stacked meter: the ring on one side and its texts beside it, or a bar under its texts.</summary>
	private static UiStack Row(string prefix, Meter meter, UsageWidgetSettings settings, UiState<UsageDisplay> display)
	{
		var key = KeyOf(prefix, meter);
		var select = SelectorOf(meter, settings);
		var texts = MeterTexts.For(meter);
		var levelColor = LevelColorOf(settings, display, select);
		var start = UiComponentAlignments.Start;

		var labels = new List<UiElement>();
		if (settings.Shows(TileElement.Titles))
		{
			labels.Add(Text(key + "-title", UiText.Of(TitleOf(meter)), 0.085, settings.Text(texts.Title), texts.Title, start));
		}

		if (settings.Style == UsageWidgetStyles.Bar && settings.Shows(TileElement.Percentages))
		{
			labels.Add(Text(key + "-percent", UiText.From(() => select(display.Value).PercentText), 0.12, settings.Text(texts.Percent), texts.Percent, start, bold: true));
		}

		if (settings.Shows(TileElement.Details))
		{
			labels.Add(Text(key + "-detail", UiText.From(() => select(display.Value).Detail), 0.075, settings.Text(texts.Detail), texts.Detail, start));
		}

		if (settings.Style == UsageWidgetStyles.Bar)
		{
			return new UiStack
			{
				Key = key,
				Direction = UiComponentDirections.Vertical,
				Align = start,
				Justify = UiComponentJustify.Center,
				Gap = 0.015,
				Children = [.. labels, Bar(key, display, select, levelColor)],
			};
		}

		return new UiStack
		{
			Key = key,
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Justify = UiComponentJustify.Start,
			Gap = 0.05,
			Children =
			[
				Ring(key, display, select, levelColor, settings.Text(texts.Percent), texts.Percent, settings.Shows(TileElement.Percentages)),
				new UiStack
				{
					Key = key + "-labels",
					Direction = UiComponentDirections.Vertical,
					Align = start,
					Justify = UiComponentJustify.Center,
					Gap = 0.01,
					Fill = true,
					Children = labels,
				},
			],
		};
	}

	private static UiLayer Ring(
		string key,
		UiState<UsageDisplay> display,
		Func<UsageDisplay, WindowDisplay> select,
		Func<string> levelColor,
		TextStyle percent,
		TileText percentKind,
		bool showPercent)
	{
		var layers = new List<UiElement>
		{
			new UiGauge
			{
				Key = key + "-gauge",
				Level = UiValue.From(() => select(display.Value).Level),
				StartAngle = 0,
				EndAngle = 360,
				Thickness = UiLength.OfParent(0.1, 0.05),
				LevelColor = UiValue.From(levelColor),
				TrackColor = Palette.Track,
				Fill = true,
				Fallback = new UiRangeBar
				{
					Key = key + "-gauge-fallback",
					Start = 0,
					End = UiValue.From(() => select(display.Value).Level),
					StartColor = UiValue.From(levelColor),
					EndColor = UiValue.From(levelColor),
				},
			},
		};

		if (showPercent)
		{
			// A layer stacks its children at their own size, so the reading sits in a filling, centred stack to
			// land in the middle of the ring. Its size is a share of the ring, so it fits any tile.
			layers.Add(new UiStack
			{
				Key = key + "-center",
				Direction = UiComponentDirections.Vertical,
				Align = UiComponentAlignments.Center,
				Justify = UiComponentJustify.Center,
				Fill = true,
				Children =
				[
					new UiTextRun
					{
						Key = key + "-percent",
						Text = UiText.From(() => select(display.Value).PercentText),
						Size = UiSize.FromParent(Math.Min(0.4, 0.28 * percent.Scale), 0.1),
						MinSize = 0.03,
						MaxLines = 1,
						Weight = UiComponentTextWeights.SemiBold,
						Color = percent.Color ?? Palette.DefaultColor(percentKind),
						FontFace = Font(percent),
						Digits = 3,
						Align = UiComponentAlignments.Center,
					},
				],
			});
		}

		return new UiLayer { Key = key + "-ring", Fill = true, Children = layers };
	}

	private static UiRangeBar Bar(string key, UiState<UsageDisplay> display, Func<UsageDisplay, WindowDisplay> select, Func<string> levelColor) =>
		new()
		{
			Key = key + "-bar",
			Start = 0,
			End = UiValue.From(() => select(display.Value).Level),
			StartColor = UiValue.From(levelColor),
			EndColor = UiValue.From(levelColor),
			Thickness = 0.06,
			MainSize = 0.06,
		};
}

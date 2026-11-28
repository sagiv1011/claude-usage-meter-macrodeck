using System.Globalization;
using System.Text.Json;
using MacroDeck.Localization;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;

namespace UsageMeter.Widgets;

/// <summary>
/// The usage tile's settings in three tabs. General: style, layout, meters, texts on the tile, thresholds and
/// appearance. Texts: one collapsible category per text that is on the tile, with size, colour and font.
/// Updates: automatic refresh and the context window size. Every group and category has a small reset icon
/// beside its name, like the label-row reset Macro Deck draws for colour fields, because Macro Deck 3.0
/// draws a reset control only on colour fields itself.
/// </summary>
public static class UsageWidgetConfigView
{
	private const string FontsOptionsSource = "macrodeck.fonts";
	private const string ResetIcon = "rotate-cw";

	private static readonly Meter[] AllMeters = [Meter.FiveHour, Meter.SevenDay, Meter.Context];

	public static UiElement Build(JsonElement data)
	{
		var settings = UsageWidgetSettings.Read(data);
		var flows = new UiState<JsonElement>(
			data.ValueKind == JsonValueKind.Object && data.TryGetProperty("flows", out var stored)
				? stored.Clone()
				: JsonSerializer.SerializeToElement(Array.Empty<object>()));

		var general = new GeneralTab(settings);
		var texts = new TextsTab(data, general);
		var updates = new UpdatesTab(settings);

		return new UiWidgetConfiguration
		{
			Key = "root",
			Properties = new UiWidgetProperties
			{
				Key = "properties",
				Children = [new UiTabs { Key = "tabs", Children = [general.Build(data), texts.Build(), updates.Build()] }],
			},
			Editor = new UiWidgetEditor
			{
				Key = "editor",
				Children = [new UiActionsListEditor { Key = "flows", Binding = Bind.To(flows), CanRun = true }],
			},
		};
	}

	/// <summary>A small icon-only reset; the label is its accessible name and tooltip.</summary>
	internal static UiConfigButton ResetIconButton(string key, Action reset) =>
		new()
		{
			Key = key,
			Label = Strings.Widget.Usage.Config.Reset(),
			Icon = ResetIcon,
			Events = [UiEventHandler.On(UiConfigEvents.Activate, reset)],
		};

	/// <summary>A group heading with its reset icon at the right, shown only while something in the group differs from its default.</summary>
	internal static UiConfigStack GroupHeading(string key, LocalizedString text, Func<bool> isModified, Action reset) =>
		new()
		{
			Key = key + "-row",
			Direction = "horizontal",
			Wrap = false,
			Align = "center",
			Children =
			[
				new UiHeading { Key = key, Text = text, RowWeight = 1 },
				new UiWhen { Key = key + "-reset-when", Condition = isModified, Content = () => ResetIconButton(key + "-reset", reset) },
			],
		};

	internal static UiChoiceInput Choice(string key, LocalizedString label, UiState<string> state, bool segmented, IReadOnlyList<UiOption> options) =>
		new()
		{
			Key = key,
			Label = label,
			Segmented = segmented,
			Binding = Bind.To(state),
			Options = UiValue.Of(options),
		};

	internal sealed class GeneralTab
	{
		private readonly UiState<string> _style;
		private readonly UiState<string> _layout;
		private readonly UiState<bool> _showUpdated;
		private readonly UiState<UiThresholds> _thresholds;

		public GeneralTab(UsageWidgetSettings settings)
		{
			_style = new UiState<string>(settings.Style);
			_layout = new UiState<string>(settings.Layout);
			_showUpdated = new UiState<bool>(settings.ShowUpdated);
			_thresholds = new UiState<UiThresholds>(settings.StoredThresholds!);
			Meters = AllMeters.ToDictionary(meter => meter, meter => new UiState<bool>(settings.Shows(meter)));
			Elements = Enum.GetValues<TileElement>().ToDictionary(element => element, element => new UiState<bool>(settings.Shows(element)));
		}

		public Dictionary<Meter, UiState<bool>> Meters { get; }

		public Dictionary<TileElement, UiState<bool>> Elements { get; }

		public bool ShowsUpdated => _showUpdated.Value;

		public UiTab Build(JsonElement data) =>
			new()
			{
				Key = "general-tab",
				Label = Strings.Widget.Usage.Config.TabGeneral(),
				Children =
				[
					GroupHeading("look-heading", Strings.Widget.Usage.Config.LookHeading(),
						() => _style.Value != UsageWidgetStyles.Ring || _layout.Value != UsageWidgetLayouts.Auto,
						() =>
						{
							_style.Value = UsageWidgetStyles.Ring;
							_layout.Value = UsageWidgetLayouts.Auto;
						}),
					Choice(UsageWidgetSettings.StyleKey, Strings.Widget.Usage.Config.Style(), _style, segmented: true,
					[
						UiOption.Of(UsageWidgetStyles.Ring, Strings.Widget.Usage.Config.StyleRing()),
						UiOption.Of(UsageWidgetStyles.Bar, Strings.Widget.Usage.Config.StyleBar()),
					]),
					Choice(UsageWidgetSettings.LayoutKey, Strings.Widget.Usage.Config.Layout(), _layout, segmented: true,
					[
						UiOption.Of(UsageWidgetLayouts.Auto, Strings.Widget.Usage.Config.LayoutAuto()),
						UiOption.Of(UsageWidgetLayouts.Horizontal, Strings.Widget.Usage.Config.LayoutHorizontal()),
						UiOption.Of(UsageWidgetLayouts.Vertical, Strings.Widget.Usage.Config.LayoutVertical()),
					]),
					GroupHeading("meters-heading", Strings.Widget.Usage.Config.Metrics(),
						() => Meters.Any(pair => pair.Value.Value != UsageWidgetSettings.DefaultShows(pair.Key)),
						() =>
						{
							foreach (var (meter, state) in Meters)
							{
								state.Value = UsageWidgetSettings.DefaultShows(meter);
							}
						}),
					MeterToggle(Meter.FiveHour, Strings.Widget.Usage.FiveHour()),
					MeterToggle(Meter.SevenDay, Strings.Widget.Usage.SevenDay()),
					MeterToggle(Meter.Context, Strings.Widget.Usage.Config.ContextLong()),
					GroupHeading("elements-heading", Strings.Widget.Usage.Config.Elements(),
						() => !_showUpdated.Value || Elements.Values.Any(state => !state.Value),
						() =>
						{
							_showUpdated.Value = true;
							foreach (var state in Elements.Values)
							{
								state.Value = true;
							}
						}),
					ElementToggle(TileElement.Titles, Strings.Widget.Usage.Config.ElementTitles()),
					ElementToggle(TileElement.Percentages, Strings.Widget.Usage.Config.ElementPercentages()),
					ElementToggle(TileElement.Details, Strings.Widget.Usage.Config.ElementDetails()),
					new UiBooleanInput
					{
						Key = UsageWidgetSettings.ShowUpdatedKey,
						Label = Strings.Widget.Usage.Config.ShowUpdated(),
						Binding = Bind.To(_showUpdated),
					},
					new UiThresholdsInput
					{
						Key = UsageWidgetSettings.ThresholdsKey,
						Label = Strings.Widget.Usage.Config.Thresholds(),
						Binding = Bind.To(_thresholds),
						Min = 0,
						Max = 100,
						Step = 1,
						Unit = "%",
						DefaultValue = UsageWidgetSettings.DefaultThresholds,
						SupportsReset = true,
					},
					UiWidgetAppearance.Section(data, UiWidgetAppearanceFields.BackgroundColor | UiWidgetAppearanceFields.Border, "appearance"),
				],
			};

		/// <summary>The last meter that is on cannot be switched off, so a tile always shows something.</summary>
		private UiBooleanInput MeterToggle(Meter meter, LocalizedString label) =>
			new()
			{
				Key = UsageWidgetSettings.MeterKey(meter),
				Label = label,
				Disabled = UiValue.From(() => Meters[meter].Value && Meters.Values.Count(state => state.Value) == 1),
				Binding = Bind.To(Meters[meter]),
			};

		private UiBooleanInput ElementToggle(TileElement element, LocalizedString label) =>
			new()
			{
				Key = UsageWidgetSettings.ElementKey(element),
				Label = label,
				Binding = Bind.To(Elements[element]),
			};
	}

	/// <summary>
	/// One collapsible category per text that is on the tile. Only one category is open at a time, so the tab
	/// stays a short list of names.
	/// </summary>
	internal sealed class TextsTab
	{
		private readonly GeneralTab _general;
		private readonly List<TextSection> _sections;
		private readonly UiState<string> _open = new(string.Empty);

		public TextsTab(JsonElement data, GeneralTab general)
		{
			_general = general;
			_sections = [.. Enum.GetValues<TileText>().Select(text => new TextSection(data, text, _open))];
		}

		public UiTab Build() =>
			new()
			{
				Key = "texts-tab",
				Label = Strings.Widget.Usage.Config.TabTexts(),
				Children =
				[
					new UiProse { Key = "texts-intro", Variant = "muted", Text = Strings.Widget.Usage.Config.TextsIntro() },
					.. _sections.Select(section => section.Build(IsShown(section.Text))),
				],
			};

		private Func<bool> IsShown(TileText text)
		{
			if (text == TileText.Updated)
			{
				return () => _general.ShowsUpdated;
			}

			var meter = AllMeters.First(m => MeterTexts.For(m) is var texts && (texts.Title == text || texts.Percent == text || texts.Detail == text));
			var meterTexts = MeterTexts.For(meter);
			var element = text == meterTexts.Title ? TileElement.Titles : text == meterTexts.Percent ? TileElement.Percentages : TileElement.Details;
			return () => _general.Meters[meter].Value && _general.Elements[element].Value;
		}
	}

	internal sealed class TextSection
	{
		private readonly UiState<double> _size;
		private readonly UiState<string> _color;
		private readonly UiState<string> _font;
		private readonly UiState<string> _open;

		public TextSection(JsonElement data, TileText text, UiState<string> open)
		{
			Text = text;
			_open = open;
			var current = TextStyleKeys.Read(data, text);
			_size = new UiState<double>(current.ScalePercent);
			_color = new UiState<string>(current.Color ?? Palette.DefaultColor(text));
			_font = new UiState<string>(current.FontFaceId ?? string.Empty);
		}

		public TileText Text { get; }

		private string Key => TextStyleKeys.Prefix(Text);

		private bool IsOpen => _open.Value == Key;

		private bool IsModified =>
			Math.Abs(_size.Value - TextStyle.DefaultScale) > 0.01
			|| !string.Equals(_color.Value, Palette.DefaultColor(Text), StringComparison.OrdinalIgnoreCase)
			|| _font.Value.Length > 0;

		private void Reset()
		{
			_size.Value = TextStyle.DefaultScale;
			_color.Value = Palette.DefaultColor(Text);
			_font.Value = string.Empty;
		}

		/// <summary>The category's name row (open or close it, reset it), and its fields while open.</summary>
		public UiWhen Build(Func<bool> isShown) =>
			new()
			{
				Key = Key + "-when",
				Condition = isShown,
				Content = () => new UiConfigStack
				{
					Key = Key + "-section",
					Direction = "vertical",
					Children =
					[
						new UiConfigStack
						{
							Key = Key + "-header",
							Direction = "horizontal",
							Wrap = false,
							Align = "center",
							Children =
							[
								new UiConfigButton
								{
									Key = Key + "-toggle",
									Label = TextLabel(Text),
									Icon = UiValue.From(() => IsOpen ? "chevron-down" : "chevron-right"),
									IconWithLabel = true,
									RowWeight = 1,
									Events = [UiEventHandler.On(UiConfigEvents.Activate, () => _open.Value = IsOpen ? string.Empty : Key)],
								},
								new UiWhen { Key = Key + "-reset-when", Condition = () => IsModified, Content = () => ResetIconButton(Key + "-reset", Reset) },
							],
						},
						new UiWhen { Key = Key + "-fields-when", Condition = () => IsOpen, Content = Fields },
					],
				},
			};

		private UiConfigStack Fields() =>
			new()
			{
				Key = Key + "-fields",
				Direction = "vertical",
				Children =
				[
					new UiNumberInput
					{
						Key = TextStyleKeys.Size(Text),
						Label = Strings.Widget.Usage.Config.TextSize(),
						Min = TextStyle.MinScale,
						Max = TextStyle.MaxScale,
						Step = 5,
						ShowSlider = true,
						Binding = Bind.To(_size),
					},
					new UiColorInput
					{
						Key = TextStyleKeys.Color(Text),
						Label = Strings.Widget.Usage.Config.TextColor(),
						SupportsReset = true,
						DefaultValue = Palette.DefaultColor(Text),
						Binding = Bind.To(_color),
					},
					new UiDynamicChoiceInput
					{
						Key = TextStyleKeys.Font(Text),
						Label = Strings.Widget.Usage.Config.TextFont(),
						Placeholder = Strings.Widget.Usage.Config.DefaultFont(),
						OptionsSourceId = FontsOptionsSource,
						DynamicOptions = true,
						Binding = Bind.To(_font),
					},
				],
			};

		private static LocalizedString TextLabel(TileText text) => text switch
		{
			TileText.FiveHourTitle => Strings.Widget.Usage.Config.TextFiveHourTitle(),
			TileText.FiveHourPercent => Strings.Widget.Usage.Config.TextFiveHourPercent(),
			TileText.FiveHourReset => Strings.Widget.Usage.Config.TextFiveHourReset(),
			TileText.SevenDayTitle => Strings.Widget.Usage.Config.TextSevenDayTitle(),
			TileText.SevenDayPercent => Strings.Widget.Usage.Config.TextSevenDayPercent(),
			TileText.SevenDayReset => Strings.Widget.Usage.Config.TextSevenDayReset(),
			TileText.ContextTitle => Strings.Widget.Usage.Config.TextContextTitle(),
			TileText.ContextPercent => Strings.Widget.Usage.Config.TextContextPercent(),
			TileText.ContextDetail => Strings.Widget.Usage.Config.TextContextDetail(),
			_ => Strings.Widget.Usage.Config.TextUpdated(),
		};
	}

	internal sealed class UpdatesTab
	{
		private readonly UiState<string> _autoRefresh;
		private readonly UiState<string> _contextWindow;

		public UpdatesTab(UsageWidgetSettings settings)
		{
			_autoRefresh = new UiState<string>(settings.AutoRefreshMinutes.ToString(CultureInfo.InvariantCulture));
			_contextWindow = new UiState<string>(settings.ContextWindow?.ToString(CultureInfo.InvariantCulture) ?? UsageWidgetSettings.ContextWindowAuto);
		}

		private static string DefaultInterval => UsageWidgetSettings.DefaultAutoRefreshMinutes.ToString(CultureInfo.InvariantCulture);

		public UiTab Build() =>
			new()
			{
				Key = "updates-tab",
				Label = Strings.Widget.Usage.Config.TabUpdates(),
				Children =
				[
					new UiProse { Key = "updates-intro", Text = Strings.Widget.Usage.Config.UpdatesIntro() },
					GroupHeading("updates-heading", Strings.Widget.Usage.Config.UpdatesHeading(),
						() => _autoRefresh.Value != DefaultInterval || _contextWindow.Value != UsageWidgetSettings.ContextWindowAuto,
						() =>
						{
							_autoRefresh.Value = DefaultInterval;
							_contextWindow.Value = UsageWidgetSettings.ContextWindowAuto;
						}),
					Choice(UsageWidgetSettings.AutoRefreshKey, Strings.Widget.Usage.Config.AutoRefresh(), _autoRefresh, segmented: false,
					[
						.. UsageWidgetSettings.AutoRefreshChoices.Select(minutes => minutes == 0
							? UiOption.Of("0", Strings.Widget.Usage.Config.AutoRefreshOff())
							: minutes < 1
								? UiOption.Of(minutes.ToString(CultureInfo.InvariantCulture), Strings.Widget.Usage.Config.AutoRefreshSeconds((int)Math.Round(minutes * 60)))
								: UiOption.Of(minutes.ToString(CultureInfo.InvariantCulture), Strings.Widget.Usage.Config.AutoRefreshMinutes((int)minutes))),
					]),
					Choice(UsageWidgetSettings.ContextWindowKey, Strings.Widget.Usage.Config.ContextWindow(), _contextWindow, segmented: true,
					[
						UiOption.Of(UsageWidgetSettings.ContextWindowAuto, Strings.Widget.Usage.Config.ContextWindowAuto()),
						UiOption.Of("200000", "200k"),
						UiOption.Of("1000000", "1M"),
					]),
				],
			};
	}
}

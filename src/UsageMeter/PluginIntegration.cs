using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Variables;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MacroDeck.Plugin.Hosting;
using Serilog;
using UsageMeter.Usage;
using UsageMeter.Widgets;

namespace UsageMeter;

/// <summary>
/// The plugin's one integration: usage variables, the usage tile, and the refresh and open-Claude actions.
/// </summary>
public sealed class PluginIntegration : IPluginIntegration, IVariableProvider, IWidgetTypeProvider, IUiProvider
{
	public const string UsageWidgetLocalId = "usage";

	private static readonly TimeSpan VariableRefresh = TimeSpan.FromSeconds(10);

	private readonly ILogger _logger;
	private readonly PluginMetadata _metadata;
	private readonly UsageDisplayState _display;
	private readonly UiState<UsageDisplay> _sample = new(UsageDisplay.Sample);
	private readonly AutoRefreshScheduler _autoRefresh;
	private string? _usageWidgetType;

	public PluginIntegration(
		ILogger logger,
		PluginMetadata metadata,
		UsageDisplayState display,
		UsageRefresher refresher,
		AutoRefreshScheduler autoRefresh)
	{
		_autoRefresh = autoRefresh;
		_logger = logger.ForContext<PluginIntegration>();
		_metadata = metadata;
		_display = display;
		Actions = [new RefreshUsageAction(refresher), new OpenClaudeAction(logger)];
	}

	public IReadOnlyList<IActionDefinition> Actions { get; }

	public string ProviderName => "Claude usage";

	public Task InitializeAsync(IIntegrationContext context)
	{
		_logger.Information("Initialized.");
		return Task.CompletedTask;
	}

	public Task ShutdownAsync() => Task.CompletedTask;

	public IReadOnlyList<VariableDefinition> Variables { get; } =
	[
		VariableDefinition.Eager("claude_five_hour_percent", VariableType.Numeric, 0, VariableRefresh)
			with { Id = "five-hour-percent", Unit = "%", DisplayName = Strings.Variables.FiveHourPercent() },
		VariableDefinition.Eager("claude_seven_day_percent", VariableType.Numeric, 0, VariableRefresh)
			with { Id = "seven-day-percent", Unit = "%", DisplayName = Strings.Variables.SevenDayPercent() },
		VariableDefinition.Eager("claude_five_hour_resets_in", VariableType.Text, null, VariableRefresh)
			with { Id = "five-hour-resets-in", DisplayName = Strings.Variables.FiveHourResetsIn() },
		VariableDefinition.Eager("claude_seven_day_resets_in", VariableType.Text, null, VariableRefresh)
			with { Id = "seven-day-resets-in", DisplayName = Strings.Variables.SevenDayResetsIn() },
		VariableDefinition.Eager("claude_context_percent", VariableType.Numeric, 0, VariableRefresh)
			with { Id = "context-percent", Unit = "%", DisplayName = Strings.Variables.ContextPercent() },
		VariableDefinition.Eager("claude_model", VariableType.Text, null, VariableRefresh)
			with { Id = "model", DisplayName = Strings.Variables.Model() },
		VariableDefinition.Eager("claude_project", VariableType.Text, null, VariableRefresh)
			with { Id = "project", DisplayName = Strings.Variables.Project() },
		VariableDefinition.Eager("claude_usage_age_minutes", VariableType.Numeric, 0, VariableRefresh)
			with { Id = "usage-age-minutes", Unit = "min", DisplayName = Strings.Variables.UsageAgeMinutes() },
		VariableDefinition.Eager("claude_usage_is_current", VariableType.Boolean, null, VariableRefresh)
			with { Id = "usage-is-current", DisplayName = Strings.Variables.UsageIsCurrent() },
	];

	public ValueTask<VariableReading> ReadAsync(string localId, CancellationToken cancellationToken = default)
	{
		var display = _display.Current;
		if (!display.HasData)
		{
			return ValueTask.FromResult(VariableReading.Unavailable);
		}

		var reading = localId switch
		{
			"five-hour-percent" => Numeric(display.FiveHour),
			"seven-day-percent" => Numeric(display.SevenDay),
			"five-hour-resets-in" => display.FiveHour.HasValue ? VariableReading.Of(display.FiveHour.Detail) : VariableReading.Unavailable,
			"seven-day-resets-in" => display.SevenDay.HasValue ? VariableReading.Of(display.SevenDay.Detail) : VariableReading.Unavailable,
			"context-percent" => Numeric(display.Context),
			"model" => Text(display.Model),
			"project" => Text(display.Project),
			"usage-age-minutes" => VariableReading.Of(display.AgeMinutes),
			"usage-is-current" => VariableReading.Of(display.IsCurrent),
			_ => VariableReading.Unavailable,
		};
		return ValueTask.FromResult(reading);
	}

	private static VariableReading Text(string? value) =>
		value is null ? VariableReading.Unavailable : VariableReading.Of(value);

	private static VariableReading Numeric(WindowDisplay window) =>
		window.HasValue ? VariableReading.Of(Math.Round(window.Percent), 0, 100, 1) : VariableReading.Unavailable;

	public async Task InitializeAsync(IWidgetTypeProviderContext context, CancellationToken cancellationToken = default)
	{
		var registration = await context.RegisterWidgetTypeAsync(UsageWidgetDescriptor(_metadata.Id), cancellationToken)
			.ConfigureAwait(false);

		// The default Short Press block names the integration id. The plugin id is expected to be that id; if the
		// host qualifies the type differently, register again with the id it actually uses.
		var integrationId = registration.WidgetTypeId.Split("::")[0];
		if (integrationId != _metadata.Id)
		{
			registration = await context.RegisterWidgetTypeAsync(UsageWidgetDescriptor(integrationId), cancellationToken)
				.ConfigureAwait(false);
		}

		_usageWidgetType = registration.WidgetTypeId;
	}

	private static WidgetTypeDescriptor UsageWidgetDescriptor(string integrationId) =>
		new(
			UsageWidgetLocalId,
			Strings.Widget.Usage.Name(),
			Strings.Widget.Usage.Description(),
			DefaultData: UsageWidgetSettings.BuildDefaultData(integrationId),
			DataSchema: UsageWidgetSettings.DataSchema,
			HasConfiguration: true)
		{
			SupportsFlows = true,
			DefaultShortPressAction = new WidgetDefaultAction(RefreshUsageAction.ActionId, new Dictionary<string, string>()),
			AppearanceProperties = [WidgetAppearanceProperty.BackgroundColor],
		};

	public IReadOnlyList<WidgetTypeDescriptor> GetWidgetTypes() => [];

	public IReadOnlyList<UiSurfaceDeclaration> Surfaces { get; } =
	[
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Preview, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive },
	];

	public IReadOnlyList<UiPageDeclaration> Pages { get; } = [];

	public Task<IUiSession?> CreateSessionAsync(UiSessionRequest request, CancellationToken cancellationToken)
	{
		var surface = request.Surface;
		var widgetType = _usageWidgetType;
		UiElement? root = null;
		IDisposable? owned = null;

		if (widgetType is not null && UiWidgetSurface.IsConfigurationFor(surface, widgetType))
		{
			root = UsageWidgetConfigView.Build(UiWidgetSurface.Data(surface));
		}
		else if (widgetType is not null && UiWidgetSurface.IsFor(surface, widgetType))
		{
			var settings = UsageWidgetSettings.Read(UiWidgetSurface.Data(surface));
			var isSample = UiWidgetSurface.IsSampleRequested(surface);
			root = UsageWidgetView.Build(settings, isSample ? _sample : _display.State);
			if (!isSample && surface.Kind == UiSurfaceKinds.Widget)
			{
				owned = _autoRefresh.Register(settings.AutoRefreshMinutes);
			}
		}

		return Task.FromResult<IUiSession?>(root is null ? null : new ViewSession(new UiView(surface, root), owned));
	}
}

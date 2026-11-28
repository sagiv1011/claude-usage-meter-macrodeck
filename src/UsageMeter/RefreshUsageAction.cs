using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using UsageMeter.Usage;

namespace UsageMeter;

/// <summary>Fetches fresh usage through the user's Claude Code. The usage tile's default Short Press action.</summary>
public sealed class RefreshUsageAction : IActionDefinition
{
	public const string ActionId = "refresh-usage";

	private readonly UsageRefresher _refresher;

	public RefreshUsageAction(UsageRefresher refresher) => _refresher = refresher;

	public string Id => ActionId;

	public LocalizedText Name => Strings.Actions.RefreshUsage.Name();

	public LocalizedText Description => Strings.Actions.RefreshUsage.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } = [];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.All;

	public ActionRiskCategory RiskCategory => ActionRiskCategory.Programs;

	public IActionExecutor CreateExecutor() => new Executor(_refresher);

	private sealed class Executor : IActionExecutor
	{
		private readonly UsageRefresher _refresher;

		public Executor(UsageRefresher refresher) => _refresher = refresher;

		/// <summary>Answers at once: the refresh itself takes a few seconds and the tile shows its progress.</summary>
		public Task<ActionResult> ExecuteAsync(ActionExecutionContext context) =>
			Task.FromResult(_refresher.TryStart()
				? ActionResult.Accepted(Strings.Actions.RefreshUsage.Started())
				: ActionResult.Failed(ActionErrorCodes.NotFound, Strings.Actions.RefreshUsage.NotFound()));
	}
}

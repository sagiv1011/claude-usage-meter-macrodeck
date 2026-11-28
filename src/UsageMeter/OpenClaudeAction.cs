using System.ComponentModel;
using System.Diagnostics;
using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using Serilog;

namespace UsageMeter;

/// <summary>
/// Opens the Claude desktop app through its registered <c>claude://</c> link, which works for every way
/// the app is installed (store package or installer) without knowing its path.
/// </summary>
public sealed class OpenClaudeAction : IActionDefinition
{
	public const string ActionId = "open-claude";

	private readonly ILogger _logger;

	public OpenClaudeAction(ILogger logger) => _logger = logger.ForContext<OpenClaudeAction>();

	public string Id => ActionId;

	public LocalizedText Name => Strings.Actions.OpenClaude.Name();

	public LocalizedText Description => Strings.Actions.OpenClaude.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } = [];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.All;

	public ActionRiskCategory RiskCategory => ActionRiskCategory.Programs;

	public IActionExecutor CreateExecutor() => new Executor(_logger);

	private sealed class Executor : IActionExecutor
	{
		private readonly ILogger _logger;

		public Executor(ILogger logger) => _logger = logger;

		public Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			try
			{
				using var process = Process.Start(new ProcessStartInfo("claude://") { UseShellExecute = true });
				return ActionResult.SucceededTask;
			}
			catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
			{
				_logger.Warning(ex, "Opening the Claude desktop app failed");
				return Task.FromResult(ActionResult.Failed(
					ActionErrorCodes.Unavailable,
					Strings.Actions.OpenClaude.Failed()));
			}
		}
	}
}

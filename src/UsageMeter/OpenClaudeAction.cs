using System.ComponentModel;
using System.Diagnostics;
using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using Serilog;
using UsageMeter.Usage;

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

	/// <summary>
	/// The Microsoft Store package registers <c>claude://</c> without the classic registry command, so the desktop
	/// app's data folder also counts as a handler.
	/// </summary>
	public static bool IsHandledOnWindows(bool hasRegistryCommand, IEnumerable<string> desktopDataRoots) =>
		hasRegistryCommand || desktopDataRoots.Any(Directory.Exists);

	private sealed class Executor : IActionExecutor
	{
		private readonly ILogger _logger;

		public Executor(ILogger logger) => _logger = logger;

		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			// Without the Claude desktop app nothing handles claude://. Windows would then wait for a person to pick
			// an app, and Linux would do nothing at all. Say so at once instead of starting anything.
			if (!await IsLinkRegisteredAsync(context.CancellationToken).ConfigureAwait(false))
			{
				return ActionResult.Failed(
					ActionErrorCodes.Unavailable,
					Strings.Actions.OpenClaude.Failed());
			}

			// Starting through the shell can take a moment; the action answers at once and never blocks the plugin.
			_ = Task.Run(() =>
			{
				try
				{
					using var process = Process.Start(new ProcessStartInfo("claude://") { UseShellExecute = true });
				}
				catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
				{
					_logger.Warning(ex, "Opening the Claude desktop app failed");
				}
			});
			return ActionResult.Success();
		}

		private static async Task<bool> IsLinkRegisteredAsync(CancellationToken cancellationToken)
		{
			if (OperatingSystem.IsLinux())
			{
				return await HasLinuxHandlerAsync(cancellationToken).ConfigureAwait(false);
			}

			if (!OperatingSystem.IsWindows())
			{
				return true;
			}

			try
			{
				using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"claude\shell\open\command");
				return IsHandledOnWindows(key is not null, ClaudeDesktop.DataRoots());
			}
			catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
			{
				return true;
			}
		}

		/// <summary>Where the desktop cannot be asked, the link is tried anyway.</summary>
		private static async Task<bool> HasLinuxHandlerAsync(CancellationToken cancellationToken)
		{
			var start = new ProcessStartInfo("xdg-mime") { RedirectStandardOutput = true };
			foreach (var argument in new[] { "query", "default", "x-scheme-handler/claude" })
			{
				start.ArgumentList.Add(argument);
			}

			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(TimeSpan.FromSeconds(5));
			try
			{
				using var process = Process.Start(start);
				if (process is null)
				{
					return true;
				}

				var handler = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
				await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
				return process.ExitCode != 0 || !string.IsNullOrWhiteSpace(handler);
			}
			catch (Exception ex) when (ex is Win32Exception or InvalidOperationException
				|| (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
			{
				return true;
			}
		}
	}
}

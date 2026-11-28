using MacroDeck.Ui.Runtime;

namespace UsageMeter.Usage;

/// <summary>
/// Turns every poll of <see cref="UsageMonitor"/> into a <see cref="UsageDisplay"/> held in a UI state, so
/// every open tile updates from one place.
/// </summary>
public sealed class UsageDisplayState : IDisposable
{
	private readonly UsageMonitor _monitor;

	public UsageDisplayState(UsageMonitor monitor)
	{
		_monitor = monitor;
		State = new UiState<UsageDisplay>(Compute());
		_monitor.Polled += OnPolled;
	}

	public UiState<UsageDisplay> State { get; }

	public UsageMonitor Monitor => _monitor;

	public UsageDisplay Current => State.Peek();

	public UsageDisplay Compute() =>
		UsageDisplay.From(_monitor.Current, _monitor.Now, UsageMonitor.MaxFreshAge) with { IsRefreshing = _monitor.IsRefreshing };

	public void Dispose() => _monitor.Polled -= OnPolled;

	private void OnPolled(object? sender, EventArgs e) => State.Value = Compute();
}

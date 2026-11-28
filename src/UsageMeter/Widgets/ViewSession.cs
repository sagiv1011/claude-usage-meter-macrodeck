using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Patches;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Runtime;

namespace UsageMeter.Widgets;

/// <summary>The adapter between a <see cref="UiView"/> and the host's session contract.</summary>
public sealed class ViewSession : IUiSession
{
	private readonly UiView _view;
	private readonly IDisposable? _owned;

	/// <param name="owned">Released with the session, for example the tile's automatic refresh registration.</param>
	public ViewSession(UiView view, IDisposable? owned = null)
	{
		_view = view;
		_owned = owned;
		_view.Changed += OnViewChanged;
		_view.HandlerFaulted += OnHandlerFaulted;
	}

	public event EventHandler? Changed;

	public event EventHandler<UiSessionFaultedEventArgs>? Faulted;

	public UiTree BuildTree() => _view.Tree;

	public IReadOnlyList<UiPatch> DrainPatches() => _view.DrainPatches();

	public void Dispatch(UiEvent uiEvent) => _view.Dispatch(uiEvent);

	public ValueTask DisposeAsync()
	{
		_view.Changed -= OnViewChanged;
		_view.HandlerFaulted -= OnHandlerFaulted;

		// A shared UI state keeps every view that reads it alive, so a view that is not disposed leaks.
		_view.Dispose();
		_owned?.Dispose();
		return ValueTask.CompletedTask;
	}

	private void OnViewChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

	private void OnHandlerFaulted(object? sender, UiHandlerFaultEventArgs fault) =>
		Faulted?.Invoke(this, new UiSessionFaultedEventArgs(fault.Exception.Message, fault.Exception));
}

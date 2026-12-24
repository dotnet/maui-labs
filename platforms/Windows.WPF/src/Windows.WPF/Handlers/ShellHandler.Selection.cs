using System.ComponentModel;
using System.Windows.Threading;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

namespace Microsoft.Maui.Handlers.WPF;

public partial class ShellHandler
{
	Shell? _selectionShell;
	ShellItem? _selectedItem;
	ShellSection? _selectedSection;
	DispatcherOperation? _selectionUpdate;

	void ConnectShellSelection()
	{
		// ConnectHandler handles first attach; SetVirtualView also handles rebinds.
		if (!ReferenceEquals(_selectionShell, VirtualView))
		{
			DisconnectShellSelection();
			_selectionShell = VirtualView;
			_selectionShell.Navigated += OnShellNavigated;
			_selectionShell.Navigating += OnShellNavigating;
			_selectionShell.PropertyChanged += OnShellPropertyChanged;
			_selectionShell.PropertyChanged += OnSelectionShellPropertyChanged;
		}
		UpdateShellSelection();
	}

	// Page, section and item level TabBar* changes only reach the Shell through its
	// appearance observers (#961 D27). Shell matches a change against the line from the
	// pivot's displayed page upwards, so the pivot must be the selected section.
	TabBarAppearanceObserver? _appearanceObserver;
	Element? _appearancePivot;

	void UpdateAppearancePivot(Element? pivot)
	{
		if (ReferenceEquals(_appearancePivot, pivot))
			return;
		if (_appearanceObserver != null && _selectionShell != null)
			((IShellController)_selectionShell).RemoveAppearanceObserver(_appearanceObserver);
		_appearanceObserver = null;
		_appearancePivot = pivot;
		if (pivot != null && _selectionShell != null)
		{
			_appearanceObserver = new TabBarAppearanceObserver(this);
			((IShellController)_selectionShell).AddAppearanceObserver(_appearanceObserver, pivot);
		}
	}

	sealed class TabBarAppearanceObserver(ShellHandler handler) : IAppearanceObserver
	{
		public void OnAppearanceChanged(ShellAppearance appearance)
		{
			if (handler.VirtualView != null)
				handler.PlatformView?.UpdateTabBarAppearance(handler.VirtualView);
		}
	}

	void DisconnectShellSelection()
	{
		_selectionUpdate?.Abort();
		_selectionUpdate = null;
		if (_selectionShell != null)
		{
			_selectionShell.Navigated -= OnShellNavigated;
			_selectionShell.Navigating -= OnShellNavigating;
			_selectionShell.PropertyChanged -= OnShellPropertyChanged;
			_selectionShell.PropertyChanged -= OnSelectionShellPropertyChanged;
		}
		UpdateAppearancePivot(null);
		if (_selectedItem != null)
			_selectedItem.PropertyChanged -= OnSelectedItemPropertyChanged;
		if (_selectedSection != null)
			DetachSelectedSection(_selectedSection);
		_selectionShell = null;
		_selectedItem = null;
		_selectedSection = null;
	}

	void UpdateShellSelection()
	{
		var item = _selectionShell?.CurrentItem;
		if (!ReferenceEquals(_selectedItem, item))
		{
			if (_selectedItem != null)
				_selectedItem.PropertyChanged -= OnSelectedItemPropertyChanged;
			_selectedItem = item;
			if (_selectedItem != null)
				_selectedItem.PropertyChanged += OnSelectedItemPropertyChanged;
		}

		var section = item?.CurrentItem;
		if (!ReferenceEquals(_selectedSection, section))
		{
			if (_selectedSection != null)
				DetachSelectedSection(_selectedSection);
			_selectedSection = section;
			if (_selectedSection != null)
			{
				_selectedSection.PropertyChanged += OnSelectedSectionPropertyChanged;
				((IShellSectionController)_selectedSection).NavigationRequested += OnSelectedSectionNavigationRequested;
			}
		}
		UpdateAppearancePivot(section);
	}

	void DetachSelectedSection(ShellSection section)
	{
		section.PropertyChanged -= OnSelectedSectionPropertyChanged;
		((IShellSectionController)section).NavigationRequested -= OnSelectedSectionNavigationRequested;
	}

	void OnSelectedSectionNavigationRequested(object? sender, NavigationRequestedEventArgs e)
	{
		// Popping back to a templated root changes no selection, and Shell defers
		// Navigated until that root exists, so materialize it once the pop settles.
		// ShellSection raises this on the UI thread and commits the stack change
		// synchronously afterwards, so the Background-priority update sees the final stack.
		if (e.RequestType is NavigationRequestType.Pop or NavigationRequestType.PopToRoot or NavigationRequestType.Remove)
			QueueSelectionUpdate();
	}

	void OnSelectionShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(Shell.CurrentItem))
			UpdateShellSelection();
	}

	void OnSelectedItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(ShellItem.CurrentItem))
		{
			UpdateShellSelection();
			QueueSelectionUpdate();
		}
	}

	void OnSelectedSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(ShellSection.CurrentItem))
			QueueSelectionUpdate();
	}

	void QueueSelectionUpdate()
	{
		if (_selectionShell == null || _selectionUpdate != null)
			return;

		// Materialize the selected template after Shell has finished updating its
		// selection, without waiting for Navigated (which needs that page to exist).
		_selectionUpdate = PlatformView.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
		{
			_selectionUpdate = null;
			if (_selectionShell != null)
				UpdateValue(nameof(Shell.CurrentItem));
		}));
	}
}

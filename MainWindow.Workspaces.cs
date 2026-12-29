using DirSnap2.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;

namespace DirSnap2;

public sealed partial class MainWindow
{
    private static readonly (string Name, Color Color)[] WorkspaceColors =
    [
        ("Blue", Color.FromArgb(255, 66, 153, 245)),
        ("Teal", Color.FromArgb(255, 24, 179, 161)),
        ("Purple", Color.FromArgb(255, 164, 120, 236)),
        ("Orange", Color.FromArgb(255, 235, 137, 55)),
        ("Pink", Color.FromArgb(255, 228, 100, 160)),
        ("Green", Color.FromArgb(255, 107, 178, 73)),
        ("Red", Color.FromArgb(255, 227, 85, 82)),
        ("Gold", Color.FromArgb(255, 214, 174, 36)),
        ("Slate", Color.FromArgb(255, 135, 148, 166))
    ];

    private bool _syncingTabs;
    private WorkspaceViewModel? _draggedWorkspace;

    private void InitializeWorkspaces()
    {
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab)) SyncTabSelection();
        };
        ViewModel.WorkspacesChanged += RefreshWorkspaceButtons;
        WorkspaceArea.SizeChanged += (_, _) => SizeWorkspaceButtons();
        WorkspaceStrip.SizeChanged += (_, _) => UpdateWorkspaceInput();
        AppTitleBar.Loaded += (_, _) =>
        {
            AppTitleBar.XamlRoot.Changed += (_, _) => UpdateWorkspaceInput();
            UpdateWorkspaceInput();
        };
        MainTabView.Loaded += (_, _) => SyncTabSelection();
        SyncTabSelection();
        RefreshWorkspaceButtons();
    }

    // TabView can select item zero while changing sources. Ignore that interim selection.
    private void SyncTabSelection()
    {
        if (_syncingTabs) return;
        _syncingTabs = true;
        try
        {
            if (!ReferenceEquals(MainTabView.TabItemsSource, ViewModel.Tabs))
                MainTabView.TabItemsSource = ViewModel.Tabs;
            MainTabView.SelectedItem = ViewModel.ActiveTab;
        }
        finally { _syncingTabs = false; }
    }

    private void MainTabView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncingTabs && sender is TabView { SelectedItem: WorkspaceTabViewModel tab }
            && ViewModel.Tabs.Contains(tab) && ViewModel.ActiveTab != tab)
            ViewModel.ActiveTab = tab;
    }

    private void UpdateWorkspaceInput()
    {
        if (WorkspaceStrip.XamlRoot is not { } root || WorkspaceStrip.ActualWidth <= 0) return;
        var origin = WorkspaceStrip.TransformToVisual(null).TransformPoint(default);
        double scale = root.RasterizationScale;
        var rect = new RectInt32((int)(origin.X * scale), (int)(origin.Y * scale),
            (int)Math.Ceiling(WorkspaceStrip.ActualWidth * scale),
            (int)Math.Ceiling(WorkspaceStrip.ActualHeight * scale));
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, new[] { rect });
    }

    private void SizeWorkspaceButtons()
    {
        var count = ViewModel.Workspaces.Count;
        double available = Math.Max(0, WorkspaceArea.ActualWidth - 64);
        bool compact = available / count < 60;
        foreach (Button button in WorkspaceButtons.Children)
        {
            button.Visibility = !compact || button.Tag == ViewModel.CurrentWorkspace
                ? Visibility.Visible : Visibility.Collapsed;
            button.Width = Math.Clamp(Math.Floor(available / (compact ? 1 : count)) - 4, 0, 130);
        }
        UpdateWorkspaceInput();
    }

    private static StackPanel WorkspaceLabel(string name, int color)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(new Ellipse { Width = 9, Height = 9,
            Fill = new SolidColorBrush(WorkspaceColors[Math.Clamp(color, 0, WorkspaceColors.Length - 1)].Color) });
        panel.Children.Add(new TextBlock { Text = name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
        return panel;
    }

    private void RefreshWorkspaceButtons()
    {
        NewWorkspace.IsEnabled = ViewModel.Workspaces.Count < MainViewModel.MaxWorkspaces;
        // Keep the same button through both clicks of a double-tap.
        while (WorkspaceButtons.Children.Count > ViewModel.Workspaces.Count)
            WorkspaceButtons.Children.RemoveAt(WorkspaceButtons.Children.Count - 1);
        for (int i = 0; i < ViewModel.Workspaces.Count; i++)
        {
            var workspace = ViewModel.Workspaces[i];
            if (i == WorkspaceButtons.Children.Count)
                WorkspaceButtons.Children.Add(CreateWorkspaceButton());
            var button = (Button)WorkspaceButtons.Children[i];
            button.Tag = workspace;
            var label = WorkspaceLabel(workspace.State.Name, workspace.State.Color);
            button.Content = label;
            var title = (TextBlock)label.Children[1];
            title.MaxWidth = Math.Max(0, button.ActualWidth - 35);
            bool active = workspace == ViewModel.CurrentWorkspace;
            title.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            if (active) button.BorderBrush = ((Ellipse)label.Children[0]).Fill;
            else button.ClearValue(Control.BorderBrushProperty);
            ToolTipService.SetToolTip(button, workspace.State.Name + " · Double-click to edit · Right-click to reorder");
        }
        SizeWorkspaceButtons();
    }

    private Button CreateWorkspaceButton()
    {
        var button = new Button { Height = 28, Padding = new Thickness(6,0,6,0),
            CornerRadius = new CornerRadius(14), CanDrag = true, AllowDrop = true };
        button.SizeChanged += (_, _) =>
        {
            if (button.Content is StackPanel label)
                ((TextBlock)label.Children[1]).MaxWidth = Math.Max(0, button.ActualWidth - 35);
        };
        button.Click += (_, _) => ViewModel.ActivateWorkspace((WorkspaceViewModel)button.Tag);
        button.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(async (_, e) =>
        {
            e.Handled = true;
            await EditWorkspaceAsync((WorkspaceViewModel)button.Tag);
        }), true);
        button.RightTapped += (_, e) =>
        {
            e.Handled = true;
            var menu = new MenuFlyout();
            AddWorkspaceActions(menu, (WorkspaceViewModel)button.Tag);
            menu.ShowAt(button);
        };
        button.DragStarting += (_, e) =>
        {
            _draggedWorkspace = (WorkspaceViewModel)button.Tag;
            e.Data.RequestedOperation = DataPackageOperation.Move;
            e.Data.SetText(_draggedWorkspace.State.Name);
        };
        button.DragOver += (_, e) =>
        {
            if (_draggedWorkspace != null) e.AcceptedOperation = DataPackageOperation.Move;
        };
        button.Drop += (_, e) =>
        {
            if (_draggedWorkspace is { } source)
            {
                ViewModel.MoveWorkspace(source, ViewModel.Workspaces.IndexOf((WorkspaceViewModel)button.Tag));
                e.Handled = true;
            }
        };
        button.DropCompleted += (_, _) => _draggedWorkspace = null;
        return button;
    }

    private void WorkspaceMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        foreach (var workspace in ViewModel.Workspaces)
        {
            var item = new ToggleMenuFlyoutItem { Text = workspace.State.Name,
                IsChecked = workspace == ViewModel.CurrentWorkspace };
            item.Click += (_, _) => ViewModel.ActivateWorkspace(workspace);
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        AddWorkspaceActions(menu, ViewModel.CurrentWorkspace);
        menu.ShowAt((Button)sender);
    }

    private void AddWorkspaceActions(MenuFlyout menu, WorkspaceViewModel workspace)
    {
        var edit = new MenuFlyoutItem { Text = "Edit Workspace" };
        edit.Click += async (_, _) => await EditWorkspaceAsync(workspace);
        menu.Items.Add(edit);

        int index = ViewModel.Workspaces.IndexOf(workspace);
        var left = new MenuFlyoutItem { Text = "Move left", Icon = new SymbolIcon(Symbol.Back), IsEnabled = index > 0 };
        var right = new MenuFlyoutItem { Text = "Move right", Icon = new SymbolIcon(Symbol.Forward),
            IsEnabled = index < ViewModel.Workspaces.Count - 1 };
        left.Click += (_, _) => ViewModel.MoveWorkspace(workspace, index - 1);
        right.Click += (_, _) => ViewModel.MoveWorkspace(workspace, index + 1);
        menu.Items.Add(left);
        menu.Items.Add(right);
        menu.Items.Add(new MenuFlyoutSeparator());
        var close = new MenuFlyoutItem { Text = "Close Workspace", IsEnabled = ViewModel.Workspaces.Count > 1 };
        close.Click += async (_, _) =>
        {
            var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, RequestedTheme = AppTitleBar.ActualTheme,
                Title = $"Close {workspace.State.Name}?", Content = $"This will close all tabs ({workspace.Count}) in this Workspace.",
                PrimaryButtonText = "Close Workspace", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (workspace.Tabs != null)
                foreach (var tab in workspace.Tabs)
                    if (!await tab.ConfirmDiscardUnsavedChangesAsync(Content.XamlRoot)) return;
            ViewModel.RemoveWorkspace(workspace);
        };
        menu.Items.Add(close);
    }

    private async void NewWorkspace_Click(object sender, RoutedEventArgs e) => await EditWorkspaceAsync(null);

    private async Task EditWorkspaceAsync(WorkspaceViewModel? workspace)
    {
        if (IsContentDialogOpen()) return;
        bool Taken(string value) => ViewModel.Workspaces.Any(w => w != workspace &&
            string.Equals(w.State.Name, value.Trim(), StringComparison.OrdinalIgnoreCase));
        int number = 1;
        while (Taken($"Workspace {number}")) number++;
        var name = new TextBox { Header = "Name", MaxLength = 40, Text = workspace?.State.Name ?? $"Workspace {number}" };
        var colors = new ComboBox { Header = "Color", HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int i = 0; i < WorkspaceColors.Length; i++)
            colors.Items.Add(WorkspaceLabel(WorkspaceColors[i].Name, i));
        colors.SelectedIndex = Math.Clamp(workspace?.State.Color ?? ViewModel.Workspaces.Count, 0, WorkspaceColors.Length - 1);
        var panel = new StackPanel { Spacing = 12, Children = { name, colors } };
        var dialog = new ContentDialog { Title = workspace == null ? "New Workspace" : "Edit Workspace",
            XamlRoot = Content.XamlRoot, RequestedTheme = AppTitleBar.ActualTheme, Content = panel,
            PrimaryButtonText = workspace == null ? "Create" : "Save", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary };
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text) && !Taken(name.Text);
        dialog.Opened += (_, _) => { name.Focus(FocusState.Programmatic); name.SelectAll(); };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (workspace == null) ViewModel.AddWorkspace(name.Text.Trim(), colors.SelectedIndex);
        else
        {
            workspace.State.Name = name.Text.Trim();
            workspace.State.Color = colors.SelectedIndex;
            ViewModel.UpdateWorkspaces();
        }
    }

    private void Tab_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TabViewItem { DataContext: WorkspaceTabViewModel tab } item) return;
        e.Handled = true;
        var menu = new MenuFlyout();
        var move = new MenuFlyoutSubItem { Text = "Move to Workspace", IsEnabled = ViewModel.Workspaces.Count > 1 };
        foreach (var workspace in ViewModel.Workspaces.Where(w => w != ViewModel.CurrentWorkspace))
        {
            var target = new MenuFlyoutItem { Text = $"{workspace.State.Name} ({workspace.Count}/{MainViewModel.MaxTabs})",
                IsEnabled = workspace.Count < MainViewModel.MaxTabs };
            target.Click += (_, _) => ViewModel.MoveTab(tab, workspace);
            move.Items.Add(target);
        }
        menu.Items.Add(move);
        menu.ShowAt(item, e.GetPosition(item));
    }
}

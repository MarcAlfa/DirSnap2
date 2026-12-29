using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DirSnap2.Models;
using DirSnap2.Services;

namespace DirSnap2.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IFileSystemService _fileSystemService;
    private readonly ITextFileService _textFileService;
    private readonly IConfigService _configService;
    private readonly IThemeService _themeService;

    public ISnapListService SnapList { get; }

    /// <summary>AI Assistant (shared by the toolbar flyout and the detached window).</summary>
    public AiChatViewModel AiChat { get; }
    public IThemeService ThemeService => _themeService;

    public ObservableCollection<WorkspaceTabViewModel> Tabs => CurrentWorkspace.Tabs!;
    public List<WorkspaceViewModel> Workspaces { get; } = new();
    public WorkspaceViewModel CurrentWorkspace { get; private set; } = null!;
    public IEnumerable<WorkspaceTabViewModel> LoadedTabs =>
        Workspaces.Where(w => w.Tabs != null).SelectMany(w => w.Tabs!);
    public event Action? WorkspacesChanged;
    public ObservableCollection<DriveInfoModel> Drives { get; } = new();
    public ObservableCollection<string> Favorites { get; } = new();
    public ObservableCollection<string> Recents { get; } = new();

    [ObservableProperty]
    private WorkspaceTabViewModel? _activeTab;

    [ObservableProperty]
    private string _currentAddressBarPath = "C:\\";

    [ObservableProperty]
    private bool _isSnapListDetached;

    [ObservableProperty]
    private bool _isAiChatDetached;

    public bool IsCurrentPathFavorite
    {
        get
        {
            var path = ActiveTab?.CurrentPath;
            if (string.IsNullOrWhiteSpace(path))
                path = CurrentAddressBarPath;
            if (string.IsNullOrWhiteSpace(path))
                return false;
            return _configService.IsFavorite(path);
        }
    }

    public string FavoriteStarGlyph => IsCurrentPathFavorite ? "\uE735" : "\uE734";

    public string FavoriteButtonToolTip => IsCurrentPathFavorite
        ? "Remove current folder from Favorites"
        : "Add current folder to Favorites";

    public void NotifyFavoriteProperties()
    {
        OnPropertyChanged(nameof(IsCurrentPathFavorite));
        OnPropertyChanged(nameof(FavoriteStarGlyph));
        OnPropertyChanged(nameof(FavoriteButtonToolTip));
    }

    partial void OnActiveTabChanged(WorkspaceTabViewModel? oldValue, WorkspaceTabViewModel? newValue)
    {
        if (oldValue != null)
        {
            oldValue.IsActiveTab = false;
            oldValue.PropertyChanged -= OnActiveTabPropertyChanged;
        }
        if (newValue != null)
        {
            CurrentWorkspace.Selected = newValue;
            newValue.PropertyChanged += OnActiveTabPropertyChanged;
            CurrentAddressBarPath = newValue.CurrentPath;
            // The file/selection sync happens in WorkspaceTabView.OnDataContextChanged,
            // once the view is actually bound to the new tab.
        }
        foreach (var t in Tabs)
        {
            t.IsActiveTab = (t == newValue);
        }
        NotifyFavoriteProperties();
        SaveWorkspace();
    }

    private void OnActiveTabPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceTabViewModel.CurrentPath) && ActiveTab != null)
        {
            CurrentAddressBarPath = ActiveTab.CurrentPath;
            NotifyFavoriteProperties();
            SaveWorkspace();
        }
        else if (e.PropertyName == nameof(WorkspaceTabViewModel.CurrentEditingFilePath))
        {
            SaveWorkspace();
        }
    }

    [RelayCommand]
    public void NavigateAddressBar()
    {
        if (ActiveTab != null && !string.IsNullOrWhiteSpace(CurrentAddressBarPath))
        {
            var target = CurrentAddressBarPath.Trim();
            if (Directory.Exists(target))
            {
                ActiveTab.NavigateTo(target);
                NotifyFavoriteProperties();
                SaveWorkspace();
            }
        }
    }

    public MainViewModel(
        IFileSystemService fileSystemService,
        ITextFileService textFileService,
        ISnapListService snapListService,
        IConfigService configService,
        IThemeService themeService)
    {
        _fileSystemService = fileSystemService;
        _textFileService = textFileService;
        _configService = configService;
        _themeService = themeService;

        SnapList = snapListService;

        ReloadDrives();
        ReloadFavoritesAndRecents();
        RestoreWorkspaceTabs();

        AiChat = new AiChatViewModel(this, configService, textFileService, new AiService());
    }

    public void ReloadDrives()
    {
        Drives.Clear();
        foreach (var drive in _fileSystemService.GetDrives())
        {
            Drives.Add(drive);
        }
    }

    public void ReloadFavoritesAndRecents()
    {
        Favorites.Clear();
        foreach (var fav in _configService.Current.Favorites)
        {
            Favorites.Add(fav);
        }

        Recents.Clear();
        foreach (var r in _configService.Current.Recents)
        {
            Recents.Add(r);
        }

        NotifyFavoriteProperties();
    }

    /// <summary>Maximum number of workspace tabs.</summary>
    public const int MaxTabs = 9;

    public const int MaxWorkspaces = 9;

    private void RestoreWorkspaceTabs()
    {
        var config = _configService.Current;
        foreach (var state in config.Workspaces.Take(MaxWorkspaces))
            Workspaces.Add(new WorkspaceViewModel(state));
        if (Workspaces.Count == 0)
            Workspaces.Add(new WorkspaceViewModel(config.Workspace));
        ActivateWorkspace(Workspaces[Math.Clamp(config.ActiveWorkspace, 0, Workspaces.Count - 1)]);
    }

    private void LoadTabs(WorkspaceViewModel workspace)
    {
        if (workspace.Tabs != null) return;
        var state = workspace.State;
        var tabs = new ObservableCollection<WorkspaceTabViewModel>();
        foreach (var item in state.Tabs.Take(MaxTabs))
            tabs.Add(new WorkspaceTabViewModel(_fileSystemService, _textFileService, SnapList, _configService, item));
        if (tabs.Count == 0)
            tabs.Add(new WorkspaceTabViewModel(_fileSystemService, _textFileService, SnapList,
                _configService, new WorkspaceTabState { Path = _configService.Current.LastPath }));
        workspace.Tabs = tabs;
        workspace.Selected = tabs[Math.Clamp(state.Active, 0, tabs.Count - 1)];
    }

    public void ActivateWorkspace(WorkspaceViewModel workspace)
    {
        if (workspace == CurrentWorkspace || !Workspaces.Contains(workspace)) return;
        LoadTabs(workspace);
        CurrentWorkspace = workspace;
        OnPropertyChanged(nameof(Tabs));
        ActiveTab = workspace.Selected;
        WorkspacesChanged?.Invoke();
    }

    public void AddWorkspace(string name, int color)
    {
        if (Workspaces.Count >= MaxWorkspaces) return;
        var workspace = new WorkspaceViewModel(new WorkspaceState
        {
            Name = name, Color = color,
            Tabs = new() { new() { Path = ActiveTab?.CurrentPath ?? _configService.Current.LastPath } }
        });
        Workspaces.Add(workspace);
        ActivateWorkspace(workspace);
    }

    public void RemoveWorkspace(WorkspaceViewModel workspace)
    {
        int index = Workspaces.IndexOf(workspace);
        if (index < 0 || Workspaces.Count <= 1) return;
        Workspaces.RemoveAt(index);
        if (workspace == CurrentWorkspace)
            ActivateWorkspace(Workspaces[Math.Min(index, Workspaces.Count - 1)]);
        if (workspace.Tabs != null)
            foreach (var tab in workspace.Tabs) tab.Dispose();
        UpdateWorkspaces();
    }

    public void MoveWorkspace(WorkspaceViewModel workspace, int targetIndex)
    {
        int currentIndex = Workspaces.IndexOf(workspace);
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= Workspaces.Count || currentIndex == targetIndex)
            return;

        Workspaces.RemoveAt(currentIndex);
        Workspaces.Insert(targetIndex, workspace);
        UpdateWorkspaces();
    }

    public void UpdateWorkspaces()
    {
        SaveWorkspace();
        WorkspacesChanged?.Invoke();
    }

    public void MoveTab(WorkspaceTabViewModel tab, WorkspaceViewModel destination)
    {
        if (destination == CurrentWorkspace || !Workspaces.Contains(destination) ||
            !Tabs.Contains(tab) || destination.Count >= MaxTabs) return;
        LoadTabs(destination);
        if (Tabs.Count == 1) AddNewTab();
        Tabs.Remove(tab);
        if (ActiveTab == tab) ActiveTab = Tabs[0];
        destination.Tabs!.Add(tab);
        destination.Selected = tab;
        ActivateWorkspace(destination);
    }

    [RelayCommand]
    public void AddNewTab(string? path = null)
    {
        if (Tabs.Count >= MaxTabs)
            return;

        var targetPath = !string.IsNullOrWhiteSpace(path)
            ? path
            : ActiveTab?.CurrentPath ?? _configService.Current.LastPath ?? "C:\\";

        var newTab = new WorkspaceTabViewModel(
            _fileSystemService,
            _textFileService,
            SnapList,
            _configService,
            new WorkspaceTabState { Path = targetPath });

        Tabs.Add(newTab);
        ActiveTab = newTab;
    }

    [RelayCommand]
    public void CloseTab(WorkspaceTabViewModel tab)
    {
        if (Tabs.Count <= 1)
        {
            // Do not close the last remaining tab: navigate it to C:\ instead
            tab.NavigateToInternal("C:\\", recordHistory: false);
            return;
        }

        int index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        tab.Dispose();

        if (ActiveTab == tab)
        {
            int nextIndex = Math.Clamp(index, 0, Tabs.Count - 1);
            ActiveTab = Tabs[nextIndex];
        }

        SaveWorkspace();
    }

    [RelayCommand]
    public void ToggleFavorite(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (_configService.IsFavorite(path))
        {
            _configService.RemoveFavorite(path);
        }
        else
        {
            _configService.AddFavorite(path);
        }

        ReloadFavoritesAndRecents();
        _configService.Save();
    }

    public void SaveWorkspace()
    {
        foreach (var workspace in Workspaces)
        {
            if (workspace.Tabs is not { Count: > 0 } tabs) continue;
            workspace.State.Tabs = tabs.Select(t => t.ToState()).ToList();
            workspace.State.Active = Math.Max(0, tabs.IndexOf(workspace.Selected!));
        }
        var config = _configService.Current;
        config.Workspaces = Workspaces.Select(w => w.State).ToList();
        config.ActiveWorkspace = Workspaces.IndexOf(CurrentWorkspace);
        config.Workspace = CurrentWorkspace.State;
        _configService.Save();
    }
}

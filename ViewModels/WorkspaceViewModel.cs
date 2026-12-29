using System.Collections.ObjectModel;
using DirSnap2.Models;

namespace DirSnap2.ViewModels;

public sealed class WorkspaceViewModel(WorkspaceState state)
{
    public WorkspaceState State { get; } = state;
    // Unvisited workspaces retain only their serialized state.
    public ObservableCollection<WorkspaceTabViewModel>? Tabs { get; internal set; }
    public WorkspaceTabViewModel? Selected { get; internal set; }
    public int Count => Tabs?.Count ?? State.Tabs.Count;
}

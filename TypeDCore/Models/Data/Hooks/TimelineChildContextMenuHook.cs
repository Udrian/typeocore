using Avalonia.Controls;
using TypeD.Models.Data;
using TypeDCore.ViewModel.Panels;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Lets editor modules add actions to a timeline layer child's context menu.</summary>
public sealed class TimelineChildContextMenuHook : Hook
{
    /// <summary>Gets or sets the current project.</summary>
    public Project Project { get; set; }
    /// <summary>Gets or sets the owning window.</summary>
    public Window Owner { get; set; }
    /// <summary>Gets or sets the timeline being edited.</summary>
    public TimelinePanelViewModel Timeline { get; set; }
    /// <summary>Gets or sets the destination layer.</summary>
    public TimelineLayer Layer { get; set; }
    /// <summary>Gets or sets the child the menu was opened on.</summary>
    public TimelineLayerTarget Target { get; set; }
    /// <summary>Gets the additional menu items.</summary>
    public List<MenuItem> Items { get; } = new();
}

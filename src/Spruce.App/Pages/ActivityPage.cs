using Microsoft.UI.Xaml;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>My Activity (SCAFFOLD: shell lane fills this in).</summary>
public sealed partial class ActivityPage(ShellViewModel shell, ActivityViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FrameworkElement CreateOverview() => new Microsoft.UI.Xaml.Controls.Grid();
}

using Microsoft.UI.Xaml;
using Spruce.App.Shell;
using Spruce.Presentation.ViewModels;

namespace Spruce.App.Pages;

/// <summary>App Installer (STUB: the installer lane fills this in).</summary>
public sealed partial class InstallerPage(ShellViewModel shell, InstallerViewModel vm, IShellUi shellUi) : ModulePage(shell, vm, shellUi)
{
    protected override FrameworkElement CreateOverview() => new Microsoft.UI.Xaml.Controls.Grid();
}

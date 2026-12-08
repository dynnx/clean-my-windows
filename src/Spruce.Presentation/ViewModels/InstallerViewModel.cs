using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

/// <summary>App Installer: the searchable, categorised grid of winget apps (STUB: the installer lane fills this in).</summary>
public sealed partial class InstallerViewModel(ModuleContext context) : ModuleViewModelBase(ModuleId.Installer, context, withFlow: false)
{
}

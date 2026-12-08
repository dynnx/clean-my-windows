using Spruce.Presentation.Models;

namespace Spruce.Presentation.ViewModels;

/// <summary>My Activity: what Clean My Windows changed (undo history) and the recommendations (SCAFFOLD: shell lane).</summary>
public sealed partial class ActivityViewModel(ModuleContext context) : ModuleViewModelBase(ModuleId.Activity, context, withFlow: false)
{
}

namespace Spruce.Presentation.Services;

/// <summary>
/// The helper refused a change because this copy of Clean My Windows isn't running as administrator (machine-wide
/// tweaks, undoing them, maintenance jobs, junk that is deleted rather than held, removing threats: docs/HELPER.md §3).
/// <see cref="Reason"/> is a plain sentence saying why the change needs it. The view-models show it through
/// <see cref="Infrastructure.UserMessages"/> and offer "Restart Clean My Windows as administrator"
/// (<see cref="ViewModels.HelperNoticeViewModel.OfferElevation"/>), never a bare error.
/// </summary>
public sealed class ElevationRequiredException(string reason, Exception? inner = null) : InvalidOperationException(reason, inner)
{
    public string Reason { get; } = reason;
}

/// <summary>A failure whose message is already a plain sentence written for the user (built by the client services
/// from <see cref="Infrastructure.UserMessages"/>). <see cref="Infrastructure.UserMessages.Describe"/> shows it as it is.</summary>
public sealed class UserMessageException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

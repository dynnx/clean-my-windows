using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Spruce.Presentation.Infrastructure;
using Spruce.Presentation.Models;
using Spruce.Presentation.Services;

namespace Spruce.Presentation.ViewModels;

public sealed record OnboardingPage(string Key, string Title, string Body, string ArtKey, string NextLabel);

/// <summary>First-run welcome: a few pages, then OnboardingSeen = true.</summary>
public sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly PreferencesViewModel _prefs;
    private readonly ISoundService _sound;

    public OnboardingViewModel(PreferencesViewModel prefs, ISoundService sound)
    {
        _prefs = prefs;
        _sound = sound;
    }

    public IReadOnlyList<OnboardingPage> Pages { get; } =
    [
        new("welcome", L.T("OnboardWelcomeTitle"), L.T("OnboardWelcomeBody"), "smart", L.T("OnboardContinue")),
        new("safety", L.T("OnboardSafetyTitle"), L.T("OnboardSafetyBody"), "protection", L.T("OnboardContinue")),
        new("helper", L.T("OnboardHelperTitle"), L.T("OnboardHelperBody"), "performance", L.T("OnboardContinue")),
        new("sound", L.T("OnboardSoundTitle"), L.T("OnboardSoundBody"), "cleanup", L.T("OnboardGetStarted")),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsFirst), nameof(IsLast), nameof(PageNumberText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Index { get; set; }

    public OnboardingPage Current => Pages[Index];
    public bool IsFirst => Index == 0;
    public bool IsLast => Index == Pages.Count - 1;
    public string PageNumberText => L.T("CountOfTotal", Index + 1, Pages.Count);

    /// <summary>Raised when the user finishes or skips.</summary>
    public event EventHandler? Completed;

    [RelayCommand]
    private void Next()
    {
        if (IsLast) { Finish(); return; }
        Index++;
        _sound.Play(SoundEvent.Tock);
    }

    [RelayCommand(CanExecute = nameof(CanBack))]
    private void Back()
    {
        if (Index == 0) return;
        Index--;
        _sound.Play(SoundEvent.Tock);
    }

    private bool CanBack() => Index > 0;

    [RelayCommand]
    private void Skip() => Finish();

    public void Restart() => Index = 0;

    private void Finish()
    {
        _prefs.OnboardingSeen = true;
        _sound.Play(SoundEvent.Close);
        Completed?.Invoke(this, EventArgs.Empty);
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        new("welcome", "Welcome to Clean My Windows", "Keep your PC clean, safe and quick. Clean My Windows shows you everything before it changes anything.", "smart", "Continue"),
        new("safety", "Every change can be undone", "Clean My Windows makes a restore point before each run and keeps a record of every change in Settings → Undo history.", "protection", "Continue"),
        new("helper", "One permission, once", "A small helper does the admin work, so you are not asked for permission every time. It runs only a fixed list of actions.", "performance", "Continue"),
        new("sound", "Sounds and motion", "Clean My Windows plays short, quiet sounds on each step. You can turn sound, snow and motion off in Settings.", "cleanup", "Get started"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsFirst), nameof(IsLast), nameof(PageNumberText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Index { get; set; }

    public OnboardingPage Current => Pages[Index];
    public bool IsFirst => Index == 0;
    public bool IsLast => Index == Pages.Count - 1;
    public string PageNumberText => $"{Index + 1} of {Pages.Count}";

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

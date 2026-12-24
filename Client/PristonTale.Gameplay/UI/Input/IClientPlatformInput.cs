namespace PristonTale.Gameplay.UI.Input;

// The host supplies platform input. All calls are on the game thread, not the Android activity thread.
public interface IClientPlatformInput
{
    MobileSticks Sticks { get; }
    void Advance(bool active, int width, int height);
    void Reset();
    void ShowTextInput();
    void HideTextInput();
}

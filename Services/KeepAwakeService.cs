using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Prevents Windows from turning off the display or entering sleep while enabled ("Caffeine" mode).
/// </summary>
public sealed class KeepAwakeService : IDisposable
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public bool IsEnabled { get; private set; }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        if (enabled)
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        else
            SetThreadExecutionState(ES_CONTINUOUS);
    }

    public bool Toggle()
    {
        SetEnabled(!IsEnabled);
        return IsEnabled;
    }

    public void Dispose()
    {
        if (IsEnabled)
            SetEnabled(false);
    }
}

using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Checks Windows CapabilityAccessManager registry keys to detect active microphone or camera usage.
/// </summary>
public static class PrivacyMonitorService
{
    public static (bool MicActive, bool CamActive, string? ActiveAppName) CheckUsage()
    {
        var (mic, micApp) = IsCapabilityInUse("microphone");
        var (cam, camApp) = IsCapabilityInUse("webcam");
        return (mic, cam, camApp ?? micApp);
    }

    private static (bool InUse, string? AppName) IsCapabilityInUse(string capability)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            if (root == null) return (false, null);

            foreach (string subName in root.GetSubKeyNames())
            {
                if (string.Equals(subName, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var np = root.OpenSubKey("NonPackaged");
                    if (np == null) continue;
                    foreach (string appKey in np.GetSubKeyNames())
                    {
                        using var app = np.OpenSubKey(appKey);
                        if (IsStopTimeZero(app))
                            return (true, CleanAppName(appKey));
                    }
                }
                else
                {
                    using var app = root.OpenSubKey(subName);
                    if (IsStopTimeZero(app))
                        return (true, CleanAppName(subName));
                }
            }
        }
        catch { }

        return (false, null);
    }

    private static bool IsStopTimeZero(RegistryKey? key)
    {
        if (key == null) return false;
        object? start = key.GetValue("LastUsedTimeStart");
        object? stop = key.GetValue("LastUsedTimeStop");
        if (start is long s && s > 0 && stop is long e && e == 0)
            return true;
        return false;
    }

    private static string CleanAppName(string raw)
    {
        string name = raw.Replace("#", @"\");
        int lastSlash = name.LastIndexOf('\\');
        if (lastSlash >= 0 && lastSlash < name.Length - 1)
            name = name[(lastSlash + 1)..];
        int underscore = name.IndexOf('_');
        if (underscore > 0 && name.Contains('.'))
            name = name[..underscore];
        return name.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
    }
}

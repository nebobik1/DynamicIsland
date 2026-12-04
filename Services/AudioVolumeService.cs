using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight Windows CoreAudio wrapper to read/set master volume and mute state with zero external packages.
/// </summary>
public static class AudioVolumeService
{
    private static IAudioMeterInformation? _cachedMeter;
    private static readonly object _meterLock = new();

    public static float GetAudioPeak()
    {
        lock (_meterLock)
        {
            try
            {
                if (_cachedMeter == null)
                    _cachedMeter = CreateAudioMeter();

                if (_cachedMeter == null) return 0f;

                int hr = _cachedMeter.GetPeakValue(out float peak);
                if (hr < 0)
                {
                    ReleaseMeter();
                    return 0f;
                }
                return Math.Clamp(peak, 0f, 1f);
            }
            catch
            {
                ReleaseMeter();
                return 0f;
            }
        }
    }

    public static void Cleanup()
    {
        lock (_meterLock)
        {
            ReleaseMeter();
        }
    }

    private static void ReleaseMeter()
    {
        if (_cachedMeter != null)
        {
            try { Marshal.ReleaseComObject(_cachedMeter); } catch { }
            _cachedMeter = null;
        }
    }

    private static IAudioMeterInformation? CreateAudioMeter()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device);
            if (device == null) return null;

            var iid = typeof(IAudioMeterInformation).GUID;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, nint.Zero, out object meterObj);
            return meterObj as IAudioMeterInformation;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    public static (int VolumePercent, bool IsMuted) GetVolume()
    {
        var ep = GetEndpointVolume();
        if (ep == null) return (50, false);
        try
        {
            ep.GetMasterVolumeLevelScalar(out float level);
            ep.GetMute(out bool muted);
            return ((int)Math.Round(Math.Clamp(level, 0f, 1f) * 100f), muted);
        }
        catch
        {
            return (50, false);
        }
        finally
        {
            Marshal.ReleaseComObject(ep);
        }
    }

    public static void SetVolume(int percent)
    {
        var ep = GetEndpointVolume();
        if (ep == null) return;
        try
        {
            float scalar = Math.Clamp(percent, 0, 100) / 100f;
            var guid = Guid.Empty;
            ep.SetMasterVolumeLevelScalar(scalar, ref guid);
        }
        catch { }
        finally
        {
            Marshal.ReleaseComObject(ep);
        }
    }

    public static bool ToggleMute()
    {
        var ep = GetEndpointVolume();
        if (ep == null) return false;
        try
        {
            ep.GetMute(out bool muted);
            var guid = Guid.Empty;
            ep.SetMute(!muted, ref guid);
            return !muted;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.ReleaseComObject(ep);
        }
    }

    private static IAudioEndpointVolume? GetEndpointVolume()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device);
            if (device == null) return null;

            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, nint.Zero, out object epObj);
            return epObj as IAudioEndpointVolume;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(nint pNotify);
        int UnregisterControlChangeNotify(nint pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float pfPeak);
    }
}

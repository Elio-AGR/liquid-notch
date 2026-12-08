using NAudio.CoreAudioApi;

namespace LiquidNotch.Services;

// System master volume of the default output device (Windows Core Audio, through NAudio)
public sealed class VolumeService : IDisposable
{
    MMDeviceEnumerator? _enum;

    // returns the new level (0..1) and whether it is muted, or null when there is no output device
    public (float Level, bool Muted)? Change(float delta)
    {
        try
        {
            _enum ??= new MMDeviceEnumerator();
            using var dev = _enum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var vol = dev.AudioEndpointVolume;

            float v = Math.Clamp(vol.MasterVolumeLevelScalar + delta, 0f, 1f);
            vol.MasterVolumeLevelScalar = v;
            if (delta > 0 && vol.Mute) vol.Mute = false;
            return (v, vol.Mute);
        }
        catch
        {
            try { _enum?.Dispose(); } catch { }
            _enum = null;
            return null;
        }
    }

    public void Dispose()
    {
        try { _enum?.Dispose(); } catch { }
        _enum = null;
    }
}
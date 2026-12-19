using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AmpliVirtuale.Audio;

/// <summary>Avvisa quando un dispositivo audio viene collegato o scollegato (per esempio le cuffie Bluetooth).</summary>
public sealed class DeviceWatcher : IMMNotificationClient, IDisposable
{
    readonly MMDeviceEnumerator en = new();

    /// <summary>Arriva da un thread di Windows, non da quello della UI.</summary>
    public event Action? Changed;

    public DeviceWatcher() => en.RegisterEndpointNotificationCallback(this);

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Changed?.Invoke();
    public void OnDeviceAdded(string pwstrDeviceId) => Changed?.Invoke();
    public void OnDeviceRemoved(string deviceId) => Changed?.Invoke();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        en.UnregisterEndpointNotificationCallback(this);
        en.Dispose();
    }
}

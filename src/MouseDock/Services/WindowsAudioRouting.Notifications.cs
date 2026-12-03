using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MouseDock.Services;

internal static partial class WindowsAudioRouting
{
    internal static IDisposable WatchEndpoints(Action topologyChanged, Action<string> defaultOutputChanged)
    {
        MMDeviceEnumerator enumerator = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            var listener = new EndpointListener(enumerator, topologyChanged, defaultOutputChanged);
            if (enumerator.RegisterEndpointNotificationCallback(listener) >= 0) return listener;
        }
        catch (COMException) { }
        enumerator?.Dispose();
        return null;
    }

    private sealed class EndpointListener(MMDeviceEnumerator enumerator, Action topologyChanged,
        Action<string> defaultOutputChanged) : IMMNotificationClient, IDisposable
    {
        public void OnDeviceAdded(string id) => topologyChanged();
        public void OnDeviceRemoved(string id) => topologyChanged();
        public void OnDeviceStateChanged(string id, DeviceState state) => topologyChanged();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) defaultOutputChanged(id);
        }

        public void OnPropertyValueChanged(string id, PropertyKey key)
        {
            if (key.Equals(ContainerKey) || key.Equals(PropertyKeys.PKEY_AudioEndpoint_FormFactor) ||
                key.Equals(PropertyKeys.PKEY_Device_FriendlyName) || key.Equals(PropertyKeys.PKEY_DeviceInterface_FriendlyName))
                topologyChanged();
        }

        public void Dispose()
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); }
            catch (COMException) { }
            finally { enumerator.Dispose(); }
        }
    }
}

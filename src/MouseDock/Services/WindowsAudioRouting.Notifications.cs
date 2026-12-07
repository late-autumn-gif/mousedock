using System;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MouseDock.Services;

internal static partial class WindowsAudioRouting
{
    internal static IDisposable WatchEndpoints(Action endpointsChanged)
    {
        MMDeviceEnumerator enumerator = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            var listener = new EndpointListener(enumerator, endpointsChanged);
            if (enumerator.RegisterEndpointNotificationCallback(listener) >= 0) return listener;
        }
        catch (COMException) { }
        enumerator?.Dispose();
        return null;
    }

    private sealed class EndpointListener(MMDeviceEnumerator enumerator, Action endpointsChanged) : IMMNotificationClient, IDisposable
    {
        public void OnDeviceAdded(string id) => endpointsChanged();
        public void OnDeviceRemoved(string id) => endpointsChanged();
        public void OnDeviceStateChanged(string id, DeviceState state) => endpointsChanged();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id)
        {
            if (flow is (DataFlow.Render or DataFlow.Capture) && role == Role.Multimedia) endpointsChanged();
        }

        public void OnPropertyValueChanged(string id, PropertyKey key)
        {
            if (key.Equals(ContainerKey) || key.Equals(PropertyKeys.PKEY_AudioEndpoint_FormFactor) ||
                key.Equals(PropertyKeys.PKEY_Device_FriendlyName) || key.Equals(PropertyKeys.PKEY_DeviceInterface_FriendlyName))
                endpointsChanged();
        }

        public void Dispose()
        {
            try { enumerator.UnregisterEndpointNotificationCallback(this); }
            catch (COMException) { }
            finally { enumerator.Dispose(); }
        }
    }
}

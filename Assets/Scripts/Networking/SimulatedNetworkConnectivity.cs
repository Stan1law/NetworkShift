using Unity.Netcode;

public enum InfrastructureServiceAvailability
{
    Available, Offline, NotConfigured, NoUplink, SwitchOffline, NotSpawned
}

// Derives results from synchronized power, IP and port state. No second topology manager/state store.
public static class SimulatedNetworkConnectivity
{
    public static NetworkedSwitch ConnectedSwitch(NetworkedDevice device)
    {
        if (device == null || !device.IsSpawned || device.NetworkManager == null) return null;
        foreach (NetworkObject obj in device.NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedSwitch sw = obj.GetComponent<NetworkedSwitch>();
            if (sw != null && sw.IsPortStateReady && sw.GetDevicePort(device.NetworkObjectId) != 0) return sw;
        }
        return null;
    }
    public static InfrastructureServiceAvailability ServiceAvailability(NetworkDeviceConfiguration configuration)
    {
        if (configuration == null || !configuration.IsSpawned) return InfrastructureServiceAvailability.NotSpawned;
        NetworkedDevice device = configuration.Device;
        if (OfficeAddressing.Validate(configuration.Settings, device.DeviceType) != DeviceConfigurationResult.Saved)
            return InfrastructureServiceAvailability.NotConfigured;
        if (device.CurrentState != NetworkDeviceState.Online) return InfrastructureServiceAvailability.Offline;
        NetworkedSwitch sw = ConnectedSwitch(device);
        if (sw == null) return InfrastructureServiceAvailability.NoUplink;
        NetworkedDevice switchDevice = sw.GetComponent<NetworkedDevice>();
        return switchDevice != null && switchDevice.CurrentState == NetworkDeviceState.Online
            ? InfrastructureServiceAvailability.Available : InfrastructureServiceAvailability.SwitchOffline;
    }
    public static DeviceConfigurationResult CheckWorkstationLink(NetworkDeviceConfiguration workstation, out NetworkedSwitch connectedSwitch)
    {
        connectedSwitch = null;
        if (workstation == null || !workstation.IsSpawned) return DeviceConfigurationResult.NotReady;
        NetworkedDevice device = workstation.Device;
        if (device.DeviceType != NetworkDeviceType.Workstation) return DeviceConfigurationResult.WrongDeviceType;
        DeviceConfigurationResult result = OfficeAddressing.Validate(workstation.Settings, device.DeviceType);
        if (result != DeviceConfigurationResult.Saved) return result;
        foreach (NetworkObject obj in device.NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkDeviceConfiguration other = obj.GetComponent<NetworkDeviceConfiguration>();
            if (other != null && other != workstation && other.IsSpawned && other.Settings.Configured &&
                other.Settings.Address == workstation.Settings.Address) return DeviceConfigurationResult.DuplicateAddress;
        }
        if (device.CurrentState != NetworkDeviceState.Online) return DeviceConfigurationResult.DeviceOffline;
        connectedSwitch = ConnectedSwitch(device);
        if (connectedSwitch == null) return DeviceConfigurationResult.NoEthernetLink;
        NetworkedDevice switchDevice = connectedSwitch.GetComponent<NetworkedDevice>();
        return switchDevice != null && switchDevice.CurrentState == NetworkDeviceState.Online
            ? DeviceConfigurationResult.ConnectionPassed : DeviceConfigurationResult.SwitchOffline;
    }
    public static DeviceConfigurationResult CheckGateway(NetworkDeviceConfiguration workstation)
    {
        DeviceConfigurationResult link = CheckWorkstationLink(workstation, out NetworkedSwitch workstationSwitch);
        if (link != DeviceConfigurationResult.ConnectionPassed) return link;
        NetworkDeviceConfiguration router = null;
        foreach (NetworkObject obj in workstation.NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkDeviceConfiguration candidate = obj.GetComponent<NetworkDeviceConfiguration>();
            if (candidate != null && candidate.IsSpawned && candidate.Device.DeviceType == NetworkDeviceType.Router &&
                candidate.Settings.Configured && candidate.Settings.Address == workstation.Settings.Gateway) { router = candidate; break; }
        }
        if (router == null) return DeviceConfigurationResult.RouterMissing;
        if (OfficeAddressing.Validate(router.Settings, NetworkDeviceType.Router) != DeviceConfigurationResult.Saved)
            return DeviceConfigurationResult.RouterNotConfigured;
        if (router.Device.CurrentState != NetworkDeviceState.Online) return DeviceConfigurationResult.RouterOffline;
        NetworkedSwitch routerSwitch = ConnectedSwitch(router.Device);
        if (routerSwitch == null) return DeviceConfigurationResult.RouterNoUplink;
        if (routerSwitch != workstationSwitch) return DeviceConfigurationResult.RouterDifferentSwitch;
        return DeviceConfigurationResult.ConnectionPassed;
    }
    public static bool CanAccessSharedFolder(NetworkDeviceConfiguration workstation, NetworkDeviceConfiguration fileServer)
    {
        return fileServer != null && fileServer.IsSpawned && fileServer.Device.DeviceType == NetworkDeviceType.Server &&
            workstation != null && workstation.NetworkManager == fileServer.NetworkManager &&
            CheckWorkstationLink(workstation, out NetworkedSwitch sw) == DeviceConfigurationResult.ConnectionPassed &&
            ServiceAvailability(fileServer) == InfrastructureServiceAvailability.Available && ConnectedSwitch(fileServer.Device) == sw;
    }
}

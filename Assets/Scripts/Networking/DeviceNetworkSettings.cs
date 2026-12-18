using System;
using Unity.Netcode;

public struct NetworkDeviceIdentity : INetworkSerializable, IEquatable<NetworkDeviceIdentity>
{
    public Unity.Collections.FixedString64Bytes Id;
    public Unity.Collections.FixedString128Bytes Name;
    public NetworkDeviceType Type;
    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    { serializer.SerializeValue(ref Id); serializer.SerializeValue(ref Name); serializer.SerializeValue(ref Type); }
    public bool Equals(NetworkDeviceIdentity other) => Id.Equals(other.Id) && Name.Equals(other.Name) && Type == other.Type;
}

public struct DeviceNetworkSettings : INetworkSerializable, IEquatable<DeviceNetworkSettings>
{
    public uint Address, Mask, Gateway, Dns, Revision;
    public bool Configured;
    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Address); serializer.SerializeValue(ref Mask);
        serializer.SerializeValue(ref Gateway); serializer.SerializeValue(ref Dns);
        serializer.SerializeValue(ref Revision); serializer.SerializeValue(ref Configured);
    }
    public bool Equals(DeviceNetworkSettings other) => Address == other.Address && Mask == other.Mask &&
        Gateway == other.Gateway && Dns == other.Dns && Revision == other.Revision && Configured == other.Configured;
}

public enum DeviceConfigurationResult
{
    Saved, ConnectionPassed, InvalidAddress, InvalidMask, InvalidGateway, InvalidDns,
    OutsideOfficeRange, DuplicateAddress, StaleRevision, NotReady, InvalidPlayer,
    PlayerTooFar, WrongDeviceType, NotConfigured, DeviceOffline, NoEthernetLink, SwitchOffline,
    RouterMissing, RouterOffline, RouterNoUplink, RouterDifferentSwitch, RouterNotConfigured
}

public static class OfficeAddressing
{
    public const uint Network = 0xC0A80A00; // 192.168.10.0
    public const uint Mask = 0xFFFFFF00;
    public const uint Router = Network + 1;
    public static bool TryParse(string text, out uint address)
    {
        address = 0;
        if (string.IsNullOrEmpty(text) || text.Length > 15) return false;
        string[] parts = text.Split('.');
        if (parts.Length != 4) return false;
        foreach (string part in parts)
        {
            if (part.Length < 1 || part.Length > 3 || (part.Length > 1 && part[0] == '0')) return false;
            uint octet = 0;
            foreach (char c in part) { if (c < '0' || c > '9') return false; octet = octet * 10 + (uint)(c - '0'); }
            if (octet > 255) return false;
            address = (address << 8) | octet;
        }
        return true;
    }
    public static string Format(uint address) => $"{address >> 24}.{(address >> 16) & 255}.{(address >> 8) & 255}.{address & 255}";
    public static bool IsUnicast(uint address)
    {
        uint first = address >> 24;
        return first > 0 && first < 224 && first != 127 && address != uint.MaxValue &&
            (address & 0xFFFF0000) != 0xA9FE0000 && address != Network && address != Network + 255;
    }
    public static DeviceConfigurationResult Parse(string address, string mask, string gateway, string dns, out DeviceNetworkSettings settings)
    {
        settings = default;
        if (!TryParse(address, out settings.Address) || !IsUnicast(settings.Address)) return DeviceConfigurationResult.InvalidAddress;
        if (!TryParse(mask, out settings.Mask)) return DeviceConfigurationResult.InvalidMask;
        uint inverse = ~settings.Mask;
        if (settings.Mask == 0 || inverse == 0 || (inverse & (inverse + 1)) != 0) return DeviceConfigurationResult.InvalidMask;
        if (!TryParse(gateway, out settings.Gateway) || !IsUnicast(settings.Gateway)) return DeviceConfigurationResult.InvalidGateway;
        if (!TryParse(dns, out settings.Dns) || !IsUnicast(settings.Dns)) return DeviceConfigurationResult.InvalidDns;
        settings.Configured = true;
        return DeviceConfigurationResult.Saved;
    }
    public static DeviceConfigurationResult Validate(DeviceNetworkSettings settings, NetworkDeviceType type)
    {
        if (!settings.Configured) return DeviceConfigurationResult.NotConfigured;
        if (!IsUnicast(settings.Address)) return DeviceConfigurationResult.InvalidAddress;
        if (settings.Mask != Mask) return DeviceConfigurationResult.InvalidMask;
        if (settings.Gateway != Router || (type != NetworkDeviceType.Router && settings.Gateway == settings.Address)) return DeviceConfigurationResult.InvalidGateway;
        if (!IsUnicast(settings.Dns)) return DeviceConfigurationResult.InvalidDns;
        if ((settings.Address & Mask) != Network || (settings.Address & 255) == 0 || (settings.Address & 255) == 255) return DeviceConfigurationResult.InvalidAddress;
        uint host = settings.Address & 255;
        bool allowed;
        switch (type)
        {
            case NetworkDeviceType.Workstation: allowed = host >= 100 && host <= 119; break;
            case NetworkDeviceType.Router: allowed = host == 1; break;
            case NetworkDeviceType.Switch: allowed = host == 2; break;
            case NetworkDeviceType.AccessPoint: allowed = host == 3; break;
            case NetworkDeviceType.Server: allowed = host == 10; break;
            case NetworkDeviceType.Printer: allowed = host == 20; break;
            default: allowed = false; break;
        }
        return allowed ? DeviceConfigurationResult.Saved : DeviceConfigurationResult.OutsideOfficeRange;
    }
    public static DeviceNetworkSettings Infrastructure(NetworkDeviceType type)
    {
        uint host;
        switch (type)
        {
            case NetworkDeviceType.Router: host = 1; break;
            case NetworkDeviceType.Switch: host = 2; break;
            case NetworkDeviceType.AccessPoint: host = 3; break;
            case NetworkDeviceType.Server: host = 10; break;
            case NetworkDeviceType.Printer: host = 20; break;
            default: return default;
        }
        return new DeviceNetworkSettings { Address = Network + host, Mask = Mask, Gateway = Router, Dns = Router, Configured = true, Revision = 1 };
    }
    public static string Explain(DeviceConfigurationResult result)
    {
        switch (result)
        {
            case DeviceConfigurationResult.Saved: return "Configuration saved by the server.";
            case DeviceConfigurationResult.ConnectionPassed: return "PASS: workstation configuration, powered Ethernet link and router uplink are available in the simulation. No real Internet or DNS test was performed.";
            case DeviceConfigurationResult.RouterMissing: return "No configured office router is available for the default gateway.";
            case DeviceConfigurationResult.RouterOffline: return "The office router is powered off or faulted.";
            case DeviceConfigurationResult.RouterNoUplink: return "Connect the router's wired uplink to the switch.";
            case DeviceConfigurationResult.RouterDifferentSwitch: return "The router and workstation must be on the same switch; inter-switch links are not implemented.";
            case DeviceConfigurationResult.RouterNotConfigured: return "The router's infrastructure configuration is unavailable.";
            case DeviceConfigurationResult.InvalidAddress: return "Enter a usable IPv4 host address using four decimal octets.";
            case DeviceConfigurationResult.InvalidMask: return "This office requires subnet mask 255.255.255.0 (/24).";
            case DeviceConfigurationResult.InvalidGateway: return "Use the office default gateway 192.168.10.1.";
            case DeviceConfigurationResult.InvalidDns: return "DNS must be a valid unicast IPv4 address (suggested: 192.168.10.1).";
            case DeviceConfigurationResult.OutsideOfficeRange: return "Workstations use 192.168.10.100–119; infrastructure addresses are reserved.";
            case DeviceConfigurationResult.DuplicateAddress: return "Rejected: another spawned device already uses that IP address.";
            case DeviceConfigurationResult.StaleRevision: return "Another player changed this device. Reload the current settings before saving.";
            case DeviceConfigurationResult.PlayerTooFar: return "Move within configuration range of the workstation.";
            case DeviceConfigurationResult.NotConfigured: return "Save a valid configuration before testing.";
            case DeviceConfigurationResult.DeviceOffline: return "Turn on the workstation with E before testing.";
            case DeviceConfigurationResult.NoEthernetLink: return "Connect this workstation to a switch before testing.";
            case DeviceConfigurationResult.SwitchOffline: return "Turn on the connected switch with E before testing.";
            default: return "Request rejected: " + result + ".";
        }
    }
}

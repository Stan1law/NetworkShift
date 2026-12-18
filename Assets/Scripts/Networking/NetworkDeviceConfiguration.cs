using System;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkedDevice))]
public class NetworkDeviceConfiguration : NetworkBehaviour
{
    [Header("Configuration access")]
    [SerializeField, Min(1f)] private float configurationDistance = 4f;
    private NetworkedDevice _device;
    private NetworkVariable<DeviceNetworkSettings> _settings = new NetworkVariable<DeviceNetworkSettings>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public NetworkedDevice Device => _device;
    public DeviceNetworkSettings Settings => _settings.Value;
    public float ConfigurationDistance => configurationDistance;
    public event Action SettingsChanged;
    public event Action<uint, DeviceConfigurationResult> RequestCompleted;
    private void Awake() => _device = GetComponent<NetworkedDevice>();
    public override void OnNetworkSpawn()
    {
        _settings.OnValueChanged += OnSettingsChanged;
        if (IsServer)
        {
            DeviceNetworkSettings initial = OfficeAddressing.Infrastructure(_device.DeviceType);
            _settings.Value = initial.Configured && !HasDuplicateAddress(initial.Address) ? initial : default;
        }
        SettingsChanged?.Invoke();
    }
    public override void OnNetworkDespawn() => _settings.OnValueChanged -= OnSettingsChanged;
    private void OnSettingsChanged(DeviceNetworkSettings oldValue, DeviceNetworkSettings newValue) => SettingsChanged?.Invoke();
    public void RequestConfigure(string address, string mask, string gateway, string dns, uint expectedRevision, uint requestId)
    {
        if (!IsSpawned || !IsClient) { RequestCompleted?.Invoke(requestId, DeviceConfigurationResult.NotReady); return; }
        // Bounded transport payloads; authoritative parsing is repeated on the server.
        DeviceConfigurationResult parsed = OfficeAddressing.Parse(address, mask, gateway, dns, out _);
        if (parsed != DeviceConfigurationResult.Saved) { RequestCompleted?.Invoke(requestId, parsed); return; }
        ConfigureRpc(new Unity.Collections.FixedString32Bytes(address), new Unity.Collections.FixedString32Bytes(mask),
            new Unity.Collections.FixedString32Bytes(gateway), new Unity.Collections.FixedString32Bytes(dns), expectedRevision, requestId);
    }
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ConfigureRpc(Unity.Collections.FixedString32Bytes address, Unity.Collections.FixedString32Bytes mask,
        Unity.Collections.FixedString32Bytes gateway, Unity.Collections.FixedString32Bytes dns,
        uint expectedRevision, uint requestId, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        DeviceConfigurationResult result = ValidateSender(sender);
        if (result == DeviceConfigurationResult.Saved && _device.DeviceType != NetworkDeviceType.Workstation) result = DeviceConfigurationResult.WrongDeviceType;
        if (result == DeviceConfigurationResult.Saved && expectedRevision != Settings.Revision) result = DeviceConfigurationResult.StaleRevision;
        DeviceNetworkSettings candidate = default;
        if (result == DeviceConfigurationResult.Saved) result = OfficeAddressing.Parse(address.ToString(), mask.ToString(), gateway.ToString(), dns.ToString(), out candidate);
        if (result == DeviceConfigurationResult.Saved) result = OfficeAddressing.Validate(candidate, _device.DeviceType);
        if (result == DeviceConfigurationResult.Saved && HasDuplicateAddress(candidate.Address)) result = DeviceConfigurationResult.DuplicateAddress;
        if (result == DeviceConfigurationResult.Saved)
        {
            candidate.Revision = Settings.Revision + 1;
            _settings.Value = candidate; // One transaction, no await/yield between duplicate check and commit.
        }
        SendResult(sender, requestId, result);
    }
    public void RequestTestConnection(uint requestId)
    {
        if (!IsSpawned || !IsClient) { RequestCompleted?.Invoke(requestId, DeviceConfigurationResult.NotReady); return; }
        TestConnectionRpc(requestId);
    }
    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void TestConnectionRpc(uint requestId, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        DeviceConfigurationResult result = ValidateSender(sender);
        if (result == DeviceConfigurationResult.Saved) result = EvaluateConnection();
        SendResult(sender, requestId, result);
    }
    private DeviceConfigurationResult ValidateSender(ulong sender)
    {
        if (!IsServer || !IsSpawned) return DeviceConfigurationResult.NotReady;
        if (!NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client) || client.PlayerObject == null || !client.PlayerObject.IsSpawned)
            return DeviceConfigurationResult.InvalidPlayer;
        float distance = Vector3.Distance(client.PlayerObject.transform.position, transform.position);
        return float.IsNaN(distance) || distance > configurationDistance ? DeviceConfigurationResult.PlayerTooFar : DeviceConfigurationResult.Saved;
    }
    private bool HasDuplicateAddress(uint address)
    {
        if (address == 0) return false;
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkDeviceConfiguration other = obj.GetComponent<NetworkDeviceConfiguration>();
            if (other != null && other != this && other.IsSpawned && other.Settings.Configured && other.Settings.Address == address) return true;
        }
        return false; // Despawned devices immediately cease reserving IPs; no persistent duplicate registry.
    }
    private DeviceConfigurationResult EvaluateConnection()
    {
        if (_device.DeviceType != NetworkDeviceType.Workstation) return DeviceConfigurationResult.WrongDeviceType;
        DeviceConfigurationResult validation = OfficeAddressing.Validate(Settings, _device.DeviceType);
        if (validation != DeviceConfigurationResult.Saved) return validation;
        if (HasDuplicateAddress(Settings.Address)) return DeviceConfigurationResult.DuplicateAddress;
        if (_device.CurrentState != NetworkDeviceState.Online) return DeviceConfigurationResult.DeviceOffline;
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedSwitch sw = obj.GetComponent<NetworkedSwitch>();
            if (sw == null || !sw.IsSpawned || sw.GetDevicePort(NetworkObjectId) == 0) continue;
            NetworkedDevice switchDevice = obj.GetComponent<NetworkedDevice>();
            return switchDevice != null && switchDevice.CurrentState == NetworkDeviceState.Online
                ? DeviceConfigurationResult.ConnectionPassed : DeviceConfigurationResult.SwitchOffline;
        }
        return DeviceConfigurationResult.NoEthernetLink;
    }
    private void SendResult(ulong sender, uint requestId, DeviceConfigurationResult result)
    {
        if (NetworkManager.ConnectedClients.ContainsKey(sender))
            ResultRpc(requestId, result, RpcTarget.Single(sender, RpcTargetUse.Temp));
    }
    [Rpc(SendTo.SpecifiedInParams)]
    private void ResultRpc(uint requestId, DeviceConfigurationResult result, RpcParams rpcParams = default) => RequestCompleted?.Invoke(requestId, result);
}

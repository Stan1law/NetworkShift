
using Unity.Netcode;
using UnityEngine;

public enum NetworkDeviceType
{
    Workstation,
    Switch,
    Router,
    Server,
    Printer,
    AccessPoint
}

public enum NetworkDeviceState
{
    Offline,
    Online,
    Faulted
}

public class NetworkedDevice : NetworkBehaviour
{
    [Header("Device Information")]
    [SerializeField] private string deviceId = "SW-001";
    [SerializeField] private string displayName = "Network Switch";
    [SerializeField] private NetworkDeviceType deviceType;

    [Header("Interaction")]
    [SerializeField] private float interactionDistance = 3f;

    [Header("Cable Connection")]
    [SerializeField] private Transform cableConnectionPoint;

    [Header("Status Indicator")]
    [SerializeField] private Renderer statusIndicator;
    [SerializeField] private Color offlineColor = Color.red;
    [SerializeField] private Color onlineColor = Color.green;
    [SerializeField] private Color faultedColor = Color.yellow;

    private NetworkVariable<NetworkDeviceState> deviceState =
        new NetworkVariable<NetworkDeviceState>(
            NetworkDeviceState.Offline,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    private NetworkVariable<NetworkDeviceIdentity> _identity = new NetworkVariable<NetworkDeviceIdentity>(
        default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public string DeviceId => IsSpawned && _identity.Value.Id.Length > 0 ? _identity.Value.Id.ToString() : deviceId;
    public string DisplayName => IsSpawned && _identity.Value.Id.Length > 0 ? _identity.Value.Name.ToString() : displayName;
    public NetworkDeviceType DeviceType => IsSpawned && _identity.Value.Id.Length > 0 ? _identity.Value.Type : deviceType;
    public NetworkDeviceState CurrentState => deviceState.Value;
    public Transform CableConnectionPoint =>
        cableConnectionPoint != null ? cableConnectionPoint : transform;

    public override void OnNetworkSpawn()
    {
        if (IsServer) InitializeIdentity();
        deviceState.OnValueChanged += OnStateChanged;
        UpdateVisual(deviceState.Value);

        Debug.Log($"{displayName} is ready. State: {deviceState.Value}");
    }

    private void InitializeIdentity()
    {
        string id = string.IsNullOrWhiteSpace(deviceId) ? "" : deviceId.Trim();
        bool duplicate = false;
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedDevice other = obj.GetComponent<NetworkedDevice>();
            if (other != null && other != this && other.IsSpawned && other.DeviceId == id) { duplicate = true; break; }
        }
        if (id.Length == 0 || duplicate || System.Text.Encoding.UTF8.GetByteCount(id) > 60)
            id = deviceType.ToString() + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 12);
        // Retained on this instance across despawn/respawn. Authored scene IDs remain unchanged.
        deviceId = id;
        string label = string.IsNullOrWhiteSpace(displayName) ? deviceType.ToString() : displayName.Trim();
        while (System.Text.Encoding.UTF8.GetByteCount(label) > 120) label = label.Substring(0, label.Length - 1);
        _identity.Value = new NetworkDeviceIdentity {
            Id = new Unity.Collections.FixedString64Bytes(id),
            Name = new Unity.Collections.FixedString128Bytes(label), Type = deviceType };
    }

    public override void OnNetworkDespawn()
    {
        deviceState.OnValueChanged -= OnStateChanged;
    }

    public void RequestTogglePower()
    {
        if (!IsSpawned || !IsClient)
            return;

        RequestTogglePowerRpc();
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestTogglePowerRpc(RpcParams rpcParams = default)
    {
        ulong senderId = rpcParams.Receive.SenderClientId;

        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(
            senderId, out NetworkClient client))
            return;

        if (client.PlayerObject == null)
            return;

        float distance = Vector3.Distance(
            client.PlayerObject.transform.position,
            transform.position
        );

        if (distance > interactionDistance)
            return;

        if (deviceState.Value == NetworkDeviceState.Faulted)
            return;

        deviceState.Value =
            deviceState.Value == NetworkDeviceState.Online
            ? NetworkDeviceState.Offline
            : NetworkDeviceState.Online;

        Debug.Log($"{displayName} changed to {deviceState.Value}");
    }

    private void OnStateChanged(
        NetworkDeviceState previous,
        NetworkDeviceState current)
    {
        UpdateVisual(current);
    }

    private void UpdateVisual(NetworkDeviceState state)
    {
        if (statusIndicator == null)
            return;

        Color color = state switch
        {
            NetworkDeviceState.Online => onlineColor,
            NetworkDeviceState.Faulted => faultedColor,
            _ => offlineColor
        };

        statusIndicator.material.color = color;
    }
}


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

    public string DeviceId => deviceId;
    public string DisplayName => displayName;
    public NetworkDeviceType DeviceType => deviceType;
    public NetworkDeviceState CurrentState => deviceState.Value;
    public Transform CableConnectionPoint =>
        cableConnectionPoint != null ? cableConnectionPoint : transform;

    public override void OnNetworkSpawn()
    {
        deviceState.OnValueChanged += OnStateChanged;
        UpdateVisual(deviceState.Value);

        Debug.Log($"{displayName} is ready. State: {deviceState.Value}");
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

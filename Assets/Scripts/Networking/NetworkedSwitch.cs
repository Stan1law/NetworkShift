using System;
using Unity.Netcode;
using UnityEngine;

public enum SwitchConnectionResult
{
    Success, NotReady, InvalidPlayer, InvalidPort, InvalidDevice,
    WrongDeviceType, PlayerTooFar, CableTooLong, PortOccupied, AlreadyConnected
}

public class NetworkedSwitch : NetworkBehaviour
{
    private const int TotalPorts = 48;
    [Header("Switch Settings")]
    [SerializeField] private float interactionDistance = 5f;
    [Tooltip("Maximum physical cable length in world units. Configure for each office layout.")]
    [SerializeField, Min(1f)] private float maximumCableDistance = 100f;
    [SerializeField, Min(0.05f)] private float cleanupInterval = 0.25f;

    // NGO 2.13 allocates IDs starting at 1 and recycles previously allocated IDs.
    // Zero is reserved here; requests for zero are rejected as a defensive guard.
    private NetworkList<ulong> portOccupants = new NetworkList<ulong>(
        null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkObject[] _serverOccupants = new NetworkObject[TotalPorts];
    private float _nextCleanup;
    public int PortCount => TotalPorts;
    public static bool SupportsWiredDevice(NetworkDeviceType type) =>
        type == NetworkDeviceType.Workstation || type == NetworkDeviceType.Router ||
        type == NetworkDeviceType.Server || type == NetworkDeviceType.Printer || type == NetworkDeviceType.AccessPoint;
    public bool IsPortStateReady => IsSpawned && portOccupants.Count == TotalPorts;
    public float InteractionDistance => interactionDistance;
    public float MaximumCableDistance => maximumCableDistance;
    public event Action PortAssignmentsChanged;
    public static event Action TopologyChanged;
    public event Action<uint, ulong, int, SwitchConnectionResult> ConnectionResultReceived;

    public override void OnNetworkSpawn()
    {
        portOccupants.OnListChanged += OnPortsChanged;
        if (IsServer)
        {
            portOccupants.Clear();
            Array.Clear(_serverOccupants, 0, TotalPorts);
            for (int i = 0; i < TotalPorts; i++) portOccupants.Add(0);
        }
        NotifyChanged();
    }

    public override void OnNetworkDespawn()
    {
        portOccupants.OnListChanged -= OnPortsChanged;
        Array.Clear(_serverOccupants, 0, TotalPorts);
        NotifyChanged();
    }

    private void OnPortsChanged(NetworkListEvent<ulong> change) => NotifyChanged();
    private void NotifyChanged()
    {
        PortAssignmentsChanged?.Invoke();
        TopologyChanged?.Invoke();
    }

    private void Update()
    {
        if (!IsServer || !IsPortStateReady || Time.unscaledTime < _nextCleanup) return;
        _nextCleanup = Time.unscaledTime + cleanupInterval;
        CleanupStaleAssignments();
    }

    private void CleanupStaleAssignments()
    {
        for (int i = 0; i < portOccupants.Count; i++)
        {
            ulong id = portOccupants[i];
            if (id == 0) continue;
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id, out NetworkObject current) ||
                current == null || !current.IsSpawned || current != _serverOccupants[i])
            {
                _serverOccupants[i] = null;
                portOccupants[i] = 0;
            }
        }
    }

    public void RequestConnectDevice(ulong deviceNetworkId, int portNumber) =>
        RequestConnectDevice(deviceNetworkId, portNumber, 0);

    public void RequestConnectDevice(ulong deviceNetworkId, int portNumber, uint requestId)
    {
        if (!IsSpawned || !IsClient)
        {
            ConnectionResultReceived?.Invoke(requestId, deviceNetworkId, portNumber, SwitchConnectionResult.NotReady);
            return;
        }
        ConnectDeviceRpc(deviceNetworkId, portNumber, requestId);
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ConnectDeviceRpc(ulong deviceNetworkId, int portNumber, uint requestId, RpcParams rpcParams = default)
    {
        ulong senderId = rpcParams.Receive.SenderClientId;
        SwitchConnectionResult outcome = TryConnectOnServer(senderId, deviceNetworkId, portNumber);
        if (NetworkManager.ConnectedClients.ContainsKey(senderId))
            ConnectionResultRpc(requestId, deviceNetworkId, portNumber, outcome,
                RpcTarget.Single(senderId, RpcTargetUse.Temp));
    }

    // No yield/await between validation and commit: competing RPCs are serialized on the server.
    private SwitchConnectionResult TryConnectOnServer(ulong senderId, ulong deviceNetworkId, int portNumber)
    {
        if (!IsServer || !IsPortStateReady) return SwitchConnectionResult.NotReady;
        if (portNumber < 1 || portNumber > TotalPorts) return SwitchConnectionResult.InvalidPort;
        if (!NetworkManager.ConnectedClients.TryGetValue(senderId, out NetworkClient client) ||
            client.PlayerObject == null || !client.PlayerObject.IsSpawned) return SwitchConnectionResult.InvalidPlayer;
        float playerDistance = Vector3.Distance(client.PlayerObject.transform.position, transform.position);
        if (float.IsNaN(playerDistance) || playerDistance > interactionDistance) return SwitchConnectionResult.PlayerTooFar;
        if (deviceNetworkId == 0 || !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(deviceNetworkId, out NetworkObject target) ||
            target == null || !target.IsSpawned || target == NetworkObject) return SwitchConnectionResult.InvalidDevice;
        NetworkedDevice device = target.GetComponent<NetworkedDevice>();
        if (device == null) return SwitchConnectionResult.InvalidDevice;
        if (!SupportsWiredDevice(device.DeviceType)) return SwitchConnectionResult.WrongDeviceType;
        float cableDistance = Vector3.Distance(target.transform.position, transform.position);
        if (float.IsNaN(cableDistance) || cableDistance > maximumCableDistance) return SwitchConnectionResult.CableTooLong;
        // Inspect all authoritative spawned switches, not an arbitrary scene lookup.
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedSwitch other = obj.GetComponent<NetworkedSwitch>();
            if (other == null || !other.IsSpawned) continue;
            other.CleanupStaleAssignments();
            if (other.GetDevicePort(deviceNetworkId) != 0) return SwitchConnectionResult.AlreadyConnected;
        }
        int index = portNumber - 1;
        if (portOccupants[index] != 0) return SwitchConnectionResult.PortOccupied;
        _serverOccupants[index] = target;
        portOccupants[index] = deviceNetworkId;
        return SwitchConnectionResult.Success;
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void ConnectionResultRpc(uint requestId, ulong deviceId, int portNumber, SwitchConnectionResult outcome, RpcParams rpcParams = default)
    {
        ConnectionResultReceived?.Invoke(requestId, deviceId, portNumber, outcome);
    }

    public int GetConnectedPortCount()
    {
        int count = 0;
        for (int i = 0; i < portOccupants.Count; i++) if (portOccupants[i] != 0) count++;
        return count;
    }
    public ulong GetConnectedDevice(int portNumber) =>
        portNumber < 1 || portNumber > portOccupants.Count ? 0 : portOccupants[portNumber - 1];
    public bool TryGetConnectedDevice(int portNumber, out ulong deviceId)
    {
        deviceId = GetConnectedDevice(portNumber);
        return IsPortStateReady && deviceId != 0;
    }
    public int GetDevicePort(ulong deviceId)
    {
        if (deviceId == 0) return 0;
        for (int i = 0; i < portOccupants.Count; i++) if (portOccupants[i] == deviceId) return i + 1;
        return 0;
    }
}

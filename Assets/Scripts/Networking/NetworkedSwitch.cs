
using Unity.Netcode;
using UnityEngine;

public class NetworkedSwitch : NetworkBehaviour
{
    private const int TotalPorts = 48;

    [Header("Switch Settings")]
    [SerializeField] private float interactionDistance = 5f;
    [SerializeField] private float maximumCableDistance = 8f;

    // Each entry stores the NetworkObjectId of the connected device.
    // Zero means that the port is empty.
    private NetworkList<ulong> portOccupants =
        new NetworkList<ulong>(
            null,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public override void OnNetworkSpawn()
    {
        // Only the server initializes the switch ports.
        if (IsServer && portOccupants.Count == 0)
        {
            for (int i = 0; i < TotalPorts; i++)
                portOccupants.Add(0);
        }

        Debug.Log(
            $"Network switch initialized: {TotalPorts} ports."
        );
    }

    public void RequestConnectDevice(ulong deviceNetworkId, int portNumber)
    {
        if (!IsSpawned || !IsClient)
            return;

        ConnectDeviceRpc(deviceNetworkId, portNumber);
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void ConnectDeviceRpc(
        ulong deviceNetworkId,
        int portNumber,
        RpcParams rpcParams = default)
    {
        // Validate requested port.
        if (portNumber < 1 || portNumber > TotalPorts)
            return;

        ulong senderId = rpcParams.Receive.SenderClientId;

        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(
            senderId, out NetworkClient client))
            return;

        if (client.PlayerObject == null)
            return;

        // Validate player distance from the switch.
        if (Vector3.Distance(
            client.PlayerObject.transform.position,
            transform.position) > interactionDistance)
            return;

        // Find the requested network device.
        if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects
            .TryGetValue(deviceNetworkId, out NetworkObject target))
            return;

        if (target.GetComponent<NetworkedDevice>() == null)
            return;

        if (target.NetworkObjectId == NetworkObject.NetworkObjectId)
            return;

        // Validate cable distance.
        if (Vector3.Distance(
            target.transform.position,
            transform.position) > maximumCableDistance)
            return;

        int portIndex = portNumber - 1;

        // Reject occupied ports.
        if (portOccupants[portIndex] != 0)
        {
            Debug.LogWarning(
                $"Port {portNumber} is already occupied."
            );
            return;
        }

        // A device can only use one port on this switch.
        for (int i = 0; i < portOccupants.Count; i++)
        {
            if (portOccupants[i] == deviceNetworkId)
            {
                Debug.LogWarning(
                    "This device is already connected to the switch."
                );
                return;
            }
        }

        // Only the server modifies the synchronized port list.
        portOccupants[portIndex] = deviceNetworkId;

        Debug.Log(
            $"Device {target.name} connected to Port {portNumber}."
        );
    }

    public int GetConnectedPortCount()
    {
        int count = 0;

        for (int i = 0; i < portOccupants.Count; i++)
        {
            if (portOccupants[i] != 0)
                count++;
        }

        return count;
    }

    public ulong GetConnectedDevice(int portNumber)
    {
        if (portNumber < 1 || portNumber > portOccupants.Count)
            return 0;

        return portOccupants[portNumber - 1];
    }
}


using Unity.Netcode;
using UnityEngine;

public class NetworkTestSwitch : NetworkBehaviour
{
    [Header("Switch Settings")]
    [SerializeField] private float interactionDistance = 5f;

    [Header("Visual")]
    [SerializeField] private Renderer statusIndicator;
    [SerializeField] private Color offColor = Color.red;
    [SerializeField] private Color onColor = Color.green;

    // Only the server can change this value.
    // Everyone can read the synchronized state.
    private NetworkVariable<bool> isOn =
        new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

    public override void OnNetworkSpawn()
    {
        isOn.OnValueChanged += OnSwitchStateChanged;

        UpdateIndicator(isOn.Value);
    }

    public override void OnNetworkDespawn()
    {
        isOn.OnValueChanged -= OnSwitchStateChanged;
    }

    private void Update()
    {
        if (!IsClient || !IsSpawned)
            return;

        if (!Input.GetKeyDown(KeyCode.E))
            return;

        if (NetworkManager.Singleton == null ||
            NetworkManager.Singleton.LocalClient == null)
            return;

        var localPlayer =
            NetworkManager.Singleton.LocalClient.PlayerObject;

        if (localPlayer == null)
            return;

        float distance = Vector3.Distance(
            localPlayer.transform.position,
            transform.position
        );

        if (distance <= interactionDistance)
        {
            RequestToggleRpc();
        }
    }

    [Rpc(SendTo.Server, RequireOwnership = false)]
    private void RequestToggleRpc(RpcParams rpcParams = default)
    {
        ulong senderId = rpcParams.Receive.SenderClientId;

        if (!NetworkManager.Singleton.ConnectedClients
            .TryGetValue(senderId, out var client))
            return;

        if (client.PlayerObject == null)
            return;

        float distance = Vector3.Distance(
            client.PlayerObject.transform.position,
            transform.position
        );

        // Server checks that the player is close enough.
        if (distance > interactionDistance)
            return;

        isOn.Value = !isOn.Value;
    }

    private void OnSwitchStateChanged(
        bool previousValue,
        bool newValue)
    {
        UpdateIndicator(newValue);
    }

    private void UpdateIndicator(bool state)
    {
        if (statusIndicator == null)
            return;

        statusIndicator.material.color =
            state ? onColor : offColor;
    }
}

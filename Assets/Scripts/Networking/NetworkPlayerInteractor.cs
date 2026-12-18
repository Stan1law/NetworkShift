
using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerInteractor : NetworkBehaviour
{
    [Header("Interaction")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private float interactionDistance = 4f;

    private int selectedPort = 1;

    private void Awake()
    {
        if (playerCamera == null)
            playerCamera = GetComponentInChildren<Camera>(true);
    }

    private void Update()
    {
        if (!IsOwner || !IsSpawned || playerCamera == null)
            return;

        // Select a switch port using number keys 1-9.
        for (int i = 1; i <= 9; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha0 + i))
            {
                selectedPort = i;
                Debug.Log($"Selected switch port: {selectedPort}");
            }
        }

        bool togglePower = Input.GetKeyDown(KeyCode.E);
        bool connectDevice = Input.GetKeyDown(KeyCode.F);

        if (!togglePower && !connectDevice)
            return;

        Ray ray = new Ray(
            playerCamera.transform.position,
            playerCamera.transform.forward
        );

        if (!Physics.Raycast(
            ray,
            out RaycastHit hit,
            interactionDistance))
            return;

        NetworkedDevice device =
            hit.collider.GetComponentInParent<NetworkedDevice>();

        if (device == null)
            return;

        if (togglePower)
        {
            device.RequestTogglePower();
        }

        if (connectDevice)
        {
            NetworkObject deviceObject =
                device.GetComponent<NetworkObject>();

            if (deviceObject == null)
            {
                Debug.LogWarning(
                    "The selected device needs a NetworkObject."
                );
                return;
            }

            NetworkedSwitch networkSwitch =
                FindFirstObjectByType<NetworkedSwitch>();

            if (networkSwitch == null)
            {
                Debug.LogWarning(
                    "No NetworkedSwitch was found in the scene."
                );
                return;
            }

            networkSwitch.RequestConnectDevice(
                deviceObject.NetworkObjectId,
                selectedPort
            );
        }
    }
}

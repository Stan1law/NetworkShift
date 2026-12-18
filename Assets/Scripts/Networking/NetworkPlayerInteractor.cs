using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerInteractor : NetworkBehaviour
{
    [Header("Interaction")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private float interactionDistance = 4f;
    private NetworkSwitchManagementUI _managementUI;
    private UnityEngine.InputSystem.InputAction _manageAction;
    private UnityEngine.InputSystem.InputAction _cancelAction;

    private void Awake()
    {
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>(true);
        _manageAction = new UnityEngine.InputSystem.InputAction("Manage switch", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/m");
        _cancelAction = new UnityEngine.InputSystem.InputAction("Close switch management", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
        _manageAction.performed += OnManage;
        _cancelAction.performed += OnCancel;
    }
    public override void OnNetworkSpawn()
    {
        if (!IsOwner) return;
        // Scene-local UI, not a shared player/switch singleton. Cache outside hot paths.
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            _managementUI = root.GetComponentInChildren<NetworkSwitchManagementUI>(true);
            if (_managementUI != null) break;
        }
        _manageAction.Enable();
        _cancelAction.Enable();
    }
    public override void OnNetworkDespawn()
    {
        _manageAction.Disable();
        _cancelAction.Disable();
        if (IsOwner && _managementUI != null) _managementUI.Close();
    }
    private void OnDisable()
    {
        _manageAction?.Disable();
        _cancelAction?.Disable();
        if (IsOwner && _managementUI != null) _managementUI.Close();
    }
    private void OnEnable()
    {
        if (IsSpawned && IsOwner) { _manageAction?.Enable(); _cancelAction?.Enable(); }
    }
    public override void OnDestroy()
    {
        _manageAction?.Dispose();
        _cancelAction?.Dispose();
        base.OnDestroy();
    }
    private void OnCancel(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        if (IsOwner && _managementUI != null && _managementUI.IsOpen) _managementUI.Close();
    }
    private void OnManage(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        if (!IsSpawned || !IsOwner || _managementUI == null || _managementUI.IsOpen || playerCamera == null) return;
        if (Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance))
        {
            NetworkedSwitch target = hit.collider.GetComponentInParent<NetworkedSwitch>();
            if (target != null) _managementUI.Open(target, NetworkObject);
        }
    }
    private void Update()
    {
        if (!IsOwner || !IsSpawned || playerCamera == null || (_managementUI != null && _managementUI.IsOpen)) return;
        if (!Input.GetKeyDown(KeyCode.E)) return;
        if (Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance))
        {
            NetworkedDevice device = hit.collider.GetComponentInParent<NetworkedDevice>();
            if (device != null) device.RequestTogglePower();
        }
    }
}

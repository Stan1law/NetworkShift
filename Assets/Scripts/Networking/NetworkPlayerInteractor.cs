using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerInteractor : NetworkBehaviour
{
    [Header("Interaction")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private float interactionDistance = 4f;
    private NetworkSwitchManagementUI _managementUI;
    private WorkstationConfigurationUI _configurationUI;
    private UnityEngine.InputSystem.InputAction _manageAction;
    private UnityEngine.InputSystem.InputAction _cancelAction;
    private UnityEngine.InputSystem.InputAction _configureAction;
    private bool IsModalOpen => (_managementUI != null && _managementUI.IsOpen) || (_configurationUI != null && _configurationUI.IsOpen);

    private void Awake()
    {
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>(true);
        _manageAction = new UnityEngine.InputSystem.InputAction("Manage switch", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/m");
        _cancelAction = new UnityEngine.InputSystem.InputAction("Close management", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
        _configureAction = new UnityEngine.InputSystem.InputAction("Configure workstation", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/c");
        _manageAction.performed += OnManage;
        _cancelAction.performed += OnCancel;
        _configureAction.performed += OnConfigure;
    }
    public override void OnNetworkSpawn()
    {
        if (!IsOwner) return;
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects())
            {
                if (_managementUI == null) _managementUI = root.GetComponentInChildren<NetworkSwitchManagementUI>(true);
                if (_configurationUI == null) _configurationUI = root.GetComponentInChildren<WorkstationConfigurationUI>(true);
            }
        _manageAction.Enable(); _cancelAction.Enable(); _configureAction.Enable();
    }
    public override void OnNetworkDespawn()
    {
        _manageAction.Disable(); _cancelAction.Disable(); _configureAction.Disable();
        CloseLocalPanels();
    }
    private void CloseLocalPanels()
    {
        if (!IsOwner) return;
        if (_managementUI != null) _managementUI.Close();
        if (_configurationUI != null) _configurationUI.Close();
    }
    private void OnDisable()
    {
        _manageAction?.Disable(); _cancelAction?.Disable(); _configureAction?.Disable();
        CloseLocalPanels();
    }
    private void OnEnable()
    {
        if (IsSpawned && IsOwner) { _manageAction?.Enable(); _cancelAction?.Enable(); _configureAction?.Enable(); }
    }
    public override void OnDestroy()
    {
        _manageAction?.Dispose(); _cancelAction?.Dispose(); _configureAction?.Dispose();
        base.OnDestroy();
    }
    private void OnCancel(UnityEngine.InputSystem.InputAction.CallbackContext context) => CloseLocalPanels();
    private void OnManage(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        if (!IsSpawned || !IsOwner || _managementUI == null || IsModalOpen || playerCamera == null) return;
        if (Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance))
        {
            NetworkedSwitch target = hit.collider.GetComponentInParent<NetworkedSwitch>();
            if (target != null) _managementUI.Open(target, NetworkObject);
        }
    }
    private void OnConfigure(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        if (!IsSpawned || !IsOwner || _configurationUI == null || IsModalOpen || playerCamera == null) return;
        if (Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance))
        {
            NetworkDeviceConfiguration target = hit.collider.GetComponentInParent<NetworkDeviceConfiguration>();
            if (target != null) _configurationUI.Open(target, NetworkObject);
        }
    }
    private void Update()
    {
        if (!IsOwner || !IsSpawned || playerCamera == null || IsModalOpen) return;
        if (!Input.GetKeyDown(KeyCode.E)) return;
        if (Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance))
        {
            NetworkedDevice device = hit.collider.GetComponentInParent<NetworkedDevice>();
            if (device != null) device.RequestTogglePower();
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

public class NetworkSwitchManagementUI : MonoBehaviour
{
    [Header("Management View")]
    [SerializeField] private GameObject modalRoot;
    [SerializeField] private TMPro.TMP_Text titleText;
    [SerializeField] private TMPro.TMP_Text countsText;
    [SerializeField] private TMPro.TMP_Text detailsText;
    [SerializeField] private TMPro.TMP_Text feedbackText;
    [SerializeField] private UnityEngine.UI.Button closeButton;
    [SerializeField] private UnityEngine.UI.Button connectButton;
    [SerializeField] private UnityEngine.UI.Button[] portButtons;
    [SerializeField] private RectTransform workstationContent;
    [SerializeField] private UnityEngine.UI.Button workstationTemplate;
    [Header("Refresh")]
    [SerializeField, Min(0.1f)] private float reconciliationInterval = 0.25f;
    [SerializeField, Min(1f)] private float requestTimeout = 10f;

    private readonly Dictionary<ulong, UnityEngine.UI.Button> _rows = new Dictionary<ulong, UnityEngine.UI.Button>();
    private readonly Dictionary<ulong, TMPro.TMP_Text> _rowLabels = new Dictionary<ulong, TMPro.TMP_Text>();
    private readonly List<NetworkedDevice> _workstations = new List<NetworkedDevice>();
    private TMPro.TMP_Text[] _portLabels;
    private NetworkedSwitch _switch;
    private NetworkObject _player;
    private PlayerMovement _movement;
    private MouseLook _look;
    private bool _movementWasEnabled, _lookWasEnabled, _cursorWasVisible;
    private CursorLockMode _cursorWasLocked;
    private int _selectedPort;
    private ulong? _selectedDevice;
    private uint _requestCounter, _pendingRequest;
    private float _pendingSince, _nextRefresh;
    public bool IsOpen => _switch != null && modalRoot != null && modalRoot.activeSelf;

    private void Awake()
    {
        _portLabels = new TMPro.TMP_Text[portButtons.Length];
        for (int i = 0; i < portButtons.Length; i++)
        {
            int port = i + 1;
            _portLabels[i] = portButtons[i].GetComponentInChildren<TMPro.TMP_Text>(true);
            portButtons[i].onClick.AddListener(() => SelectPort(port));
        }
        closeButton.onClick.AddListener(Close);
        connectButton.onClick.AddListener(ConfirmConnection);
        workstationTemplate.gameObject.SetActive(false);
        modalRoot.SetActive(false);
    }

    private void OnEnable() => NetworkedSwitch.TopologyChanged += OnTopologyChanged;
    private void OnDisable()
    {
        NetworkedSwitch.TopologyChanged -= OnTopologyChanged;
        Close();
    }
    private void OnTopologyChanged() { if (IsOpen) Refresh(); }

    public void Open(NetworkedSwitch target, NetworkObject localPlayer)
    {
        if (target == null || !target.IsSpawned || localPlayer == null || !localPlayer.IsOwner || !localPlayer.IsSpawned) return;
        if (Vector3.Distance(target.transform.position, localPlayer.transform.position) > target.InteractionDistance) return;
        Close();
        _switch = target;
        _player = localPlayer;
        _movement = localPlayer.GetComponent<PlayerMovement>();
        _look = localPlayer.GetComponentInChildren<MouseLook>(true);
        _movementWasEnabled = _movement != null && _movement.enabled;
        _lookWasEnabled = _look != null && _look.enabled;
        _cursorWasLocked = Cursor.lockState;
        _cursorWasVisible = Cursor.visible;
        if (_movement != null) _movement.enabled = false;
        if (_look != null) _look.enabled = false;
        Cursor.lockState = CursorLockMode.Confined;
        Cursor.visible = true;
        _selectedPort = 0;
        _selectedDevice = null;
        _pendingRequest = 0;
        _switch.ConnectionResultReceived += OnConnectionResult;
        modalRoot.SetActive(true);
        feedbackText.text = "Choose a wired device and an available port, then confirm.";
        Refresh();
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(portButtons[0].gameObject);
    }

    public void Close()
    {
        bool wasOpen = modalRoot != null && modalRoot.activeSelf;
        if (_switch != null) _switch.ConnectionResultReceived -= OnConnectionResult;
        if (wasOpen)
        {
            bool sessionAlive = _player != null && _player.IsSpawned && _player.IsOwner;
            if (sessionAlive)
            {
                if (_movement != null) _movement.enabled = _movementWasEnabled;
                if (_look != null) _look.enabled = _lookWasEnabled;
                Cursor.lockState = _cursorWasLocked;
                Cursor.visible = _cursorWasVisible;
            }
            else { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
        }
        if (modalRoot != null) modalRoot.SetActive(false);
        _switch = null;
        _player = null;
        _pendingRequest = 0;
    }

    private void Update()
    {
        if (modalRoot == null || !modalRoot.activeSelf) return;
        if (_switch == null || !_switch.IsSpawned || _player == null || !_player.IsSpawned || !_player.IsOwner)
        { Close(); return; }
        if (_pendingRequest != 0 && Time.unscaledTime - _pendingSince > requestTimeout)
        {
            _pendingRequest = 0;
            feedbackText.text = "No confirmation received. Check the synchronized ports before retrying.";
        }
        if (Time.unscaledTime >= _nextRefresh)
        {
            _nextRefresh = Time.unscaledTime + reconciliationInterval;
            Refresh();
        }
    }

    public void SelectPort(int port)
    {
        if (!IsOpen || port < 1 || port > _switch.PortCount || _pendingRequest != 0) return;
        _selectedPort = port;
        Refresh();
    }
    public void SelectWorkstation(ulong deviceId)
    {
        if (!IsOpen || _pendingRequest != 0) return;
        _selectedDevice = deviceId;
        Refresh();
    }
    public void ConfirmConnection()
    {
        if (!CanConnect()) return;
        if (++_requestCounter == 0) ++_requestCounter;
        _pendingRequest = _requestCounter;
        _pendingSince = Time.unscaledTime;
        feedbackText.text = "Waiting for server confirmation…";
        connectButton.interactable = false;
        _switch.RequestConnectDevice(_selectedDevice.Value, _selectedPort, _pendingRequest);
    }
    private void OnConnectionResult(uint requestId, ulong deviceId, int port, SwitchConnectionResult outcome)
    {
        if (!IsOpen || requestId != _pendingRequest || _pendingRequest == 0) return;
        _pendingRequest = 0;
        string message;
        switch (outcome)
        {
            case SwitchConnectionResult.Success: message = $"Connected {DeviceName(deviceId)} to port {port}."; break;
            case SwitchConnectionResult.AlreadyConnected: message = "Rejected: this device is already connected to a switch."; break;
            case SwitchConnectionResult.PortOccupied: message = "Rejected: another device already occupies this port."; break;
            case SwitchConnectionResult.CableTooLong: message = "Rejected: the cable exceeds this switch's configured maximum length."; break;
            case SwitchConnectionResult.PlayerTooFar: message = "Rejected: move closer to the switch."; break;
            case SwitchConnectionResult.InvalidDevice: message = "Rejected: the device is no longer available."; break;
            case SwitchConnectionResult.WrongDeviceType: message = "Rejected: this device type cannot use a wired switch port."; break;
            default: message = "Rejected: " + outcome + ". Check the session and selection."; break;
        }
        feedbackText.text = message;
        Refresh();
    }

    private NetworkManager Manager => _player != null ? _player.NetworkManager : null;
    private string DeviceName(ulong id)
    {
        if (Manager != null && Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out NetworkObject obj))
        {
            NetworkedDevice device = obj.GetComponent<NetworkedDevice>();
            if (device != null) return device.DeviceId + " · " + device.DisplayName;
        }
        return "Device " + id + " (resolving)";
    }
    private string Assignment(ulong id)
    {
        if (Manager == null) return "Session unavailable";
        foreach (NetworkObject obj in Manager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedSwitch sw = obj.GetComponent<NetworkedSwitch>();
            if (sw == null || !sw.IsSpawned) continue;
            int port = sw.GetDevicePort(id);
            if (port == 0) continue;
            NetworkedDevice device = obj.GetComponent<NetworkedDevice>();
            return (device != null ? device.DeviceId : obj.name) + " / Port " + port;
        }
        return null;
    }
    private bool CanConnect()
    {
        if (!IsOpen || !_switch.IsPortStateReady || _pendingRequest != 0 || !_selectedDevice.HasValue || _selectedPort == 0 || Manager == null) return false;
        if (_switch.GetConnectedDevice(_selectedPort) != 0 || Assignment(_selectedDevice.Value) != null) return false;
        if (!Manager.SpawnManager.SpawnedObjects.TryGetValue(_selectedDevice.Value, out NetworkObject device)) return false;
        return Vector3.Distance(_player.transform.position, _switch.transform.position) <= _switch.InteractionDistance &&
               Vector3.Distance(device.transform.position, _switch.transform.position) <= _switch.MaximumCableDistance;
    }

    public void Refresh()
    {
        if (!IsOpen || Manager == null) return;
        NetworkedDevice switchDevice = _switch.GetComponent<NetworkedDevice>();
        titleText.text = switchDevice != null ? switchDevice.DeviceId + " · " + switchDevice.DisplayName : _switch.name;
        countsText.text = _switch.IsPortStateReady
            ? $"Occupied {_switch.GetConnectedPortCount()}/48   |   Available {48 - _switch.GetConnectedPortCount()}   |   Power: {(switchDevice != null ? switchDevice.CurrentState.ToString() : "Unknown")}"
            : "Synchronizing switch ports…";
        for (int i = 0; i < portButtons.Length; i++)
        {
            ulong id = _switch.GetConnectedDevice(i + 1);
            _portLabels[i].text = $"{i + 1:00}" + (_selectedPort == i + 1 ? " ◀" : "") + "\n" +
                (!_switch.IsPortStateReady ? "Loading" : id == 0 ? "Available" : "Occupied\n" + DeviceName(id));
            portButtons[i].GetComponent<UnityEngine.UI.Image>().color = _selectedPort == i + 1
                ? new Color(0.15f, 0.4f, 0.65f) : id == 0 ? new Color(0.12f, 0.26f, 0.23f) : new Color(0.45f, 0.24f, 0.12f);
        }
        _workstations.Clear();
        foreach (NetworkObject obj in Manager.SpawnManager.SpawnedObjectsList)
        {
            NetworkedDevice device = obj.GetComponent<NetworkedDevice>();
            if (device != null && device.IsSpawned && NetworkedSwitch.SupportsWiredDevice(device.DeviceType)) _workstations.Add(device);
        }
        _workstations.Sort((a,b) => { int order = string.CompareOrdinal(a.DeviceId,b.DeviceId); return order != 0 ? order : a.NetworkObjectId.CompareTo(b.NetworkObjectId); });
        var ids = new HashSet<ulong>(_workstations.Select(d => d.NetworkObjectId));
        foreach (ulong stale in _rows.Keys.Where(id => !ids.Contains(id)).ToArray())
        { Destroy(_rows[stale].gameObject); _rows.Remove(stale); _rowLabels.Remove(stale); }
        if (_selectedDevice.HasValue && !ids.Contains(_selectedDevice.Value)) _selectedDevice = null;
        for (int i = 0; i < _workstations.Count; i++)
        {
            NetworkedDevice device = _workstations[i];
            ulong id = device.NetworkObjectId;
            if (!_rows.TryGetValue(id, out UnityEngine.UI.Button row))
            {
                row = Instantiate(workstationTemplate, workstationContent);
                row.gameObject.SetActive(true);
                row.name = "Workstation_" + device.DeviceId;
                row.onClick.AddListener(() => SelectWorkstation(id));
                _rows[id] = row;
                _rowLabels[id] = row.GetComponentInChildren<TMPro.TMP_Text>();
            }
            row.transform.SetSiblingIndex(i + 1);
            string assignment = Assignment(id);
            float length = Vector3.Distance(device.transform.position, _switch.transform.position);
            NetworkDeviceConfiguration configuration = device.GetComponent<NetworkDeviceConfiguration>();
            NetworkInfrastructureDevice infrastructure = device.GetComponent<NetworkInfrastructureDevice>();
            string ip = configuration != null && configuration.Settings.Configured ? OfficeAddressing.Format(configuration.Settings.Address) : "No IP";
            _rowLabels[id].text = device.DeviceId + " · " + device.DisplayName + "\n" +
                (assignment != null ? "Connected: " + assignment : length > _switch.MaximumCableDistance ? "Cable too long" : "Available") + " · " + device.DeviceType + "\n" +
                ip + " · " + (infrastructure != null ? infrastructure.ServiceDescription : device.CurrentState.ToString());
            row.GetComponent<UnityEngine.UI.Image>().color = _selectedDevice == id ? new Color(0.15f,0.4f,0.65f) : new Color(0.17f,0.2f,0.26f);
        }
        string portDetails = _selectedPort == 0 ? "Select a port." : $"Port {_selectedPort}: " +
            (_switch.GetConnectedDevice(_selectedPort) == 0 ? "Available" : DeviceName(_switch.GetConnectedDevice(_selectedPort)));
        string selected = !_selectedDevice.HasValue ? "Select a wired device." : DeviceName(_selectedDevice.Value);
        if (_selectedDevice.HasValue && Manager.SpawnManager.SpawnedObjects.TryGetValue(_selectedDevice.Value, out NetworkObject selectedObject))
        {
            NetworkInfrastructureDevice infrastructure = selectedObject.GetComponent<NetworkInfrastructureDevice>();
            if (infrastructure != null) selected += "\n" + infrastructure.ServiceDescription;
        }
        string reason = _workstations.Count == 0 ? "No spawned wired devices in this session." :
            _pendingRequest != 0 ? "Waiting for server." : !_switch.IsPortStateReady ? "Ports are synchronizing." :
            Vector3.Distance(_player.transform.position, _switch.transform.position) > _switch.InteractionDistance ? "Move closer to the switch." :
            _selectedDevice.HasValue && Assignment(_selectedDevice.Value) != null ? "Selected device is already connected." :
            _selectedPort > 0 && _switch.GetConnectedDevice(_selectedPort) != 0 ? "Occupied port: inspection only." :
            !CanConnect() ? "Select an available device and port within cable range." : "Ready to connect.";
        detailsText.text = portDetails + "\n" + selected + $"\nMaximum cable length: {_switch.MaximumCableDistance:0.#} units\n" + reason;
        connectButton.interactable = CanConnect();
    }
}

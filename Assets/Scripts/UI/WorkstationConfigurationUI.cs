using Unity.Netcode;
using UnityEngine;

public class WorkstationConfigurationUI : MonoBehaviour
{
    [Header("View")]
    [SerializeField] private GameObject modalRoot;
    [SerializeField] private TMPro.TMP_Text identityText;
    [SerializeField] private TMPro.TMP_Text currentText;
    [SerializeField] private TMPro.TMP_Text feedbackText;
    [SerializeField] private TMPro.TMP_InputField addressInput;
    [SerializeField] private TMPro.TMP_InputField maskInput;
    [SerializeField] private TMPro.TMP_InputField gatewayInput;
    [SerializeField] private TMPro.TMP_InputField dnsInput;
    [SerializeField] private UnityEngine.UI.Button saveButton;
    [SerializeField] private UnityEngine.UI.Button testButton;
    [SerializeField] private UnityEngine.UI.Button reloadButton;
    [SerializeField] private UnityEngine.UI.Button closeButton;
    [SerializeField, Min(1f)] private float requestTimeout = 10f;
    private NetworkDeviceConfiguration _configuration;
    private NetworkObject _player;
    private PlayerMovement _movement;
    private MouseLook _look;
    private bool _movementWasEnabled, _lookWasEnabled, _cursorWasVisible, _dirty;
    private CursorLockMode _cursorLock;
    private uint _loadedRevision, _requestCounter, _pendingRequest;
    private float _requestTime;
    public bool IsOpen => modalRoot != null && modalRoot.activeSelf;
    private void Awake()
    {
        saveButton.onClick.AddListener(Save);
        testButton.onClick.AddListener(TestConnection);
        reloadButton.onClick.AddListener(Reload);
        closeButton.onClick.AddListener(Close);
        addressInput.onValueChanged.AddListener(_ => _dirty = true);
        maskInput.onValueChanged.AddListener(_ => _dirty = true);
        gatewayInput.onValueChanged.AddListener(_ => _dirty = true);
        dnsInput.onValueChanged.AddListener(_ => _dirty = true);
        modalRoot.SetActive(false);
    }
    public void Open(NetworkDeviceConfiguration configuration, NetworkObject localPlayer)
    {
        if (configuration == null || !configuration.IsSpawned || configuration.Device.DeviceType != NetworkDeviceType.Workstation ||
            localPlayer == null || !localPlayer.IsSpawned || !localPlayer.IsOwner ||
            Vector3.Distance(localPlayer.transform.position, configuration.transform.position) > configuration.ConfigurationDistance) return;
        Close();
        _configuration = configuration;
        _player = localPlayer;
        _movement = localPlayer.GetComponent<PlayerMovement>();
        _look = localPlayer.GetComponentInChildren<MouseLook>(true);
        _movementWasEnabled = _movement != null && _movement.enabled;
        _lookWasEnabled = _look != null && _look.enabled;
        _cursorLock = Cursor.lockState;
        _cursorWasVisible = Cursor.visible;
        if (_movement != null) _movement.enabled = false;
        if (_look != null) _look.enabled = false;
        Cursor.lockState = CursorLockMode.Confined; Cursor.visible = true;
        _configuration.SettingsChanged += OnSettingsChanged;
        _configuration.RequestCompleted += OnRequestCompleted;
        modalRoot.SetActive(true);
        Reload();
        addressInput.ActivateInputField();
    }
    public void Close()
    {
        if (_configuration != null)
        {
            _configuration.SettingsChanged -= OnSettingsChanged;
            _configuration.RequestCompleted -= OnRequestCompleted;
        }
        if (IsOpen)
        {
            if (_player != null && _player.IsSpawned && _player.IsOwner)
            {
                if (_movement != null) _movement.enabled = _movementWasEnabled;
                if (_look != null) _look.enabled = _lookWasEnabled;
                Cursor.lockState = _cursorLock; Cursor.visible = _cursorWasVisible;
            }
            else { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            modalRoot.SetActive(false);
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
        }
        _configuration = null; _player = null; _pendingRequest = 0; _dirty = false;
    }
    private void OnDisable() => Close();
    public void Reload()
    {
        if (!IsOpen || _configuration == null) return;
        DeviceNetworkSettings settings = _configuration.Settings;
        _loadedRevision = settings.Revision;
        addressInput.SetTextWithoutNotify(settings.Configured ? OfficeAddressing.Format(settings.Address) : SuggestedAddress());
        maskInput.SetTextWithoutNotify(settings.Configured ? OfficeAddressing.Format(settings.Mask) : "255.255.255.0");
        gatewayInput.SetTextWithoutNotify(settings.Configured ? OfficeAddressing.Format(settings.Gateway) : "192.168.10.1");
        dnsInput.SetTextWithoutNotify(settings.Configured ? OfficeAddressing.Format(settings.Dns) : "192.168.10.1");
        _dirty = false;
        feedbackText.text = settings.Configured ? "Loaded current server configuration." : "Not configured. Edit and Save; suggested values are not yet assigned.";
        RefreshStatus();
    }
    private string SuggestedAddress()
    {
        string id = _configuration.Device.DeviceId;
        int number;
        int separator = id.LastIndexOf('-');
        return separator >= 0 && int.TryParse(id.Substring(separator + 1), out number) && number >= 1 && number <= 20
            ? OfficeAddressing.Format(OfficeAddressing.Network + 99 + (uint)number) : "192.168.10.100";
    }
    private void OnSettingsChanged()
    {
        if (!IsOpen || _configuration == null) return;
        if (!_dirty && _pendingRequest == 0) Reload();
        else if (_configuration.Settings.Revision != _loadedRevision)
            feedbackText.text = "Server settings changed. Your draft is preserved; Reload before saving if another player made this change.";
        RefreshStatus();
    }
    public void Save()
    {
        if (!IsOpen || _pendingRequest != 0 || _configuration == null) return;
        uint request = BeginRequest();
        _configuration.RequestConfigure(addressInput.text, maskInput.text, gatewayInput.text, dnsInput.text, _loadedRevision, request);
    }
    public void TestConnection()
    {
        if (!IsOpen || _pendingRequest != 0 || _configuration == null) return;
        uint request = BeginRequest();
        _configuration.RequestTestConnection(request); // Tests committed server state, not unsaved draft input.
    }
    private uint BeginRequest()
    {
        if (++_requestCounter == 0) ++_requestCounter;
        _pendingRequest = _requestCounter; _requestTime = Time.unscaledTime;
        feedbackText.text = "Waiting for server…";
        RefreshStatus();
        return _pendingRequest;
    }
    private void OnRequestCompleted(uint request, DeviceConfigurationResult result)
    {
        if (!IsOpen || request != _pendingRequest || _pendingRequest == 0) return;
        _pendingRequest = 0;
        if (result == DeviceConfigurationResult.Saved) Reload();
        feedbackText.text = OfficeAddressing.Explain(result);
        RefreshStatus();
    }
    private void Update()
    {
        if (!IsOpen) return;
        if (_configuration == null || !_configuration.IsSpawned || _player == null || !_player.IsSpawned || !_player.IsOwner) { Close(); return; }
        if (_pendingRequest != 0 && Time.unscaledTime - _requestTime > requestTimeout)
        {
            _pendingRequest = 0;
            feedbackText.text = "No response received. Reload server settings before retrying.";
        }
        RefreshStatus();
    }
    private void RefreshStatus()
    {
        if (_configuration == null) return;
        NetworkedDevice device = _configuration.Device;
        identityText.text = device.DeviceId + " · " + device.DisplayName + " · " + device.DeviceType;
        DeviceNetworkSettings settings = _configuration.Settings;
        currentText.text = settings.Configured ? $"SERVER: {OfficeAddressing.Format(settings.Address)} /24 · Gateway {OfficeAddressing.Format(settings.Gateway)} · DNS {OfficeAddressing.Format(settings.Dns)}\nRevision {settings.Revision} · Power {device.CurrentState}" : "SERVER: Not configured · Power " + device.CurrentState;
        bool canRequest = IsOpen && _configuration.IsSpawned && _player != null && _pendingRequest == 0 &&
            Vector3.Distance(_player.transform.position, _configuration.transform.position) <= _configuration.ConfigurationDistance;
        saveButton.interactable = canRequest;
        testButton.interactable = canRequest;
        reloadButton.interactable = _pendingRequest == 0;
    }
}

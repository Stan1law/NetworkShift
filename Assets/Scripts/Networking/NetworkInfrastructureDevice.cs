using UnityEngine;

[RequireComponent(typeof(NetworkedDevice), typeof(NetworkDeviceConfiguration))]
public class NetworkInfrastructureDevice : MonoBehaviour
{
    [Header("File server metadata")]
    [SerializeField] private string sharedFolderName = "Company Shared";
    private NetworkedDevice _device;
    private NetworkDeviceConfiguration _configuration;
    private void Awake()
    {
        _device = GetComponent<NetworkedDevice>();
        _configuration = GetComponent<NetworkDeviceConfiguration>();
    }
    public InfrastructureServiceAvailability Availability => SimulatedNetworkConnectivity.ServiceAvailability(_configuration);
    public bool IsAvailable => Availability == InfrastructureServiceAvailability.Available;
    public bool GatewayAvailable => _device != null && _device.DeviceType == NetworkDeviceType.Router && IsAvailable;
    public bool FileServiceOnline => _device != null && _device.DeviceType == NetworkDeviceType.Server && IsAvailable;
    public bool PrinterReady => _device != null && _device.DeviceType == NetworkDeviceType.Printer && IsAvailable;
    public bool WirelessAvailable => _device != null && _device.DeviceType == NetworkDeviceType.AccessPoint && IsAvailable;
    public string SharedFolderName => _device != null && _device.DeviceType == NetworkDeviceType.Server ? sharedFolderName : string.Empty;
    public bool CanAccessSharedFolder(NetworkDeviceConfiguration workstation) =>
        SimulatedNetworkConnectivity.CanAccessSharedFolder(workstation, _configuration);
    public string ServiceDescription
    {
        get
        {
            if (_device == null) return "Service unavailable";
            string label;
            switch (_device.DeviceType)
            {
                case NetworkDeviceType.Router: label = "Gateway"; break;
                case NetworkDeviceType.Server: label = "Shared files"; break;
                case NetworkDeviceType.Printer: label = "Printer ready"; break;
                case NetworkDeviceType.AccessPoint: label = "Wireless service"; break;
                default: label = "Service"; break;
            }
            return label + ": " + Availability;
        }
    }
}

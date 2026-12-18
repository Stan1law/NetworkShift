
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkedSwitch))]
public class NetworkCableVisualizer : MonoBehaviour
{
    [Header("Switch Reference")]
    [SerializeField] private NetworkedSwitch networkSwitch;

    [Header("Optional Port Anchors")]
    [Tooltip("Optional: assign 48 physical port transforms when using a real switch model.")]
    [SerializeField] private Transform[] portAnchors = new Transform[48];

    [Header("Temporary Test Port Layout")]
    [SerializeField] private float portFaceLocalZ = -0.51f;
    [SerializeField] private float portMinLocalX = -0.43f;
    [SerializeField] private float portMaxLocalX = 0.43f;
    [SerializeField] private float portRowY = 0.18f;

    [Header("Cable Appearance")]
    [SerializeField] private Material cableMaterial;
    [SerializeField] private Color cableColor = new Color(0.12f, 0.12f, 0.15f);
    [SerializeField] private float cableWidth = 0.025f;

    [Header("Refresh")]
    [SerializeField] private float refreshInterval = 0.1f;

    private const int TotalPorts = 48;
    private const int PortsPerRow = 24;

    private readonly Dictionary<int, LineRenderer> cableLines = new();
    private readonly Dictionary<int, ulong> deviceByPort = new();

    private Material runtimeMaterial;
    private float nextRefreshTime;

    private void Awake()
    {
        if (networkSwitch == null)
            networkSwitch = GetComponent<NetworkedSwitch>();

        if (cableMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            if (shader != null)
            {
                runtimeMaterial = new Material(shader);
                runtimeMaterial.color = cableColor;
            }
            else
            {
                Debug.LogError("No compatible cable shader was found.");
            }
        }
    }

    private void Update()
    {
        NetworkManager manager = NetworkManager.Singleton;

        if (manager == null ||
            !manager.IsListening ||
            networkSwitch == null)
            return;

        if (Time.unscaledTime < nextRefreshTime)
            return;

        nextRefreshTime = Time.unscaledTime + refreshInterval;

        RefreshCables(manager);
    }

    private void RefreshCables(NetworkManager manager)
    {
        for (int port = 1; port <= TotalPorts; port++)
        {
            ulong deviceId = networkSwitch.GetConnectedDevice(port);

            if (deviceId == 0)
            {
                RemoveCable(port);
                continue;
            }

            if (deviceByPort.TryGetValue(port, out ulong previousId) &&
                previousId != deviceId)
            {
                RemoveCable(port);
            }

            deviceByPort[port] = deviceId;

            if (!manager.SpawnManager.SpawnedObjects.TryGetValue(
                deviceId, out NetworkObject deviceObject))
            {
                RemoveCableVisualOnly(port);
                continue;
            }

            NetworkedDevice device =
                deviceObject.GetComponent<NetworkedDevice>();

            if (device == null)
            {
                RemoveCableVisualOnly(port);
                continue;
            }

            if (!cableLines.TryGetValue(port, out LineRenderer line) ||
                line == null)
            {
                line = CreateCable(port);

                if (line == null)
                    continue;
            }

            Vector3 switchPoint = GetPortWorldPosition(port);
            Vector3 devicePoint = device.CableConnectionPoint.position;

            line.SetPosition(0, switchPoint);
            line.SetPosition(1, devicePoint);
        }
    }

    private Vector3 GetPortWorldPosition(int portNumber)
    {
        int index = portNumber - 1;

        if (portAnchors != null &&
            index < portAnchors.Length &&
            portAnchors[index] != null)
        {
            return portAnchors[index].position;
        }

        // Temporary fallback: 24 ports per row, 2 rows.
        int row = index / PortsPerRow;
        int column = index % PortsPerRow;

        float horizontalPosition = Mathf.Lerp(
            portMinLocalX,
            portMaxLocalX,
            column / (float)(PortsPerRow - 1)
        );

        float verticalPosition =
            row == 0 ? portRowY : -portRowY;

        Vector3 localPosition = new Vector3(
            horizontalPosition,
            verticalPosition,
            portFaceLocalZ
        );

        return transform.TransformPoint(localPosition);
    }

    private LineRenderer CreateCable(int portNumber)
    {
        Material material =
            cableMaterial != null ? cableMaterial : runtimeMaterial;

        if (material == null)
            return null;

        GameObject cableObject =
            new GameObject($"EthernetCable_Port_{portNumber}");

        cableObject.transform.SetParent(transform, false);

        LineRenderer line = cableObject.AddComponent<LineRenderer>();

        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = cableWidth;
        line.endWidth = cableWidth;
        line.startColor = cableColor;
        line.endColor = cableColor;
        line.sharedMaterial = material;
        line.numCapVertices = 4;
        line.numCornerVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        cableLines[portNumber] = line;

        return line;
    }

    private void RemoveCable(int portNumber)
    {
        deviceByPort.Remove(portNumber);
        RemoveCableVisualOnly(portNumber);
    }

    private void RemoveCableVisualOnly(int portNumber)
    {
        if (!cableLines.TryGetValue(portNumber, out LineRenderer line))
            return;

        if (line != null)
            Destroy(line.gameObject);

        cableLines.Remove(portNumber);
    }

    private void OnDestroy()
    {
        foreach (var pair in cableLines)
        {
            if (pair.Value != null)
                Destroy(pair.Value.gameObject);
        }

        cableLines.Clear();

        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
    }
}

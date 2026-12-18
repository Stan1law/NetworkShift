using System;
using System.Collections;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

public class NetworkSwitchClientProbe : MonoBehaviour
{
    [SerializeField] private GameObject workstationPrefab;
    [SerializeField] private GameObject switchPrefab;
    private string _folder;
    private NetworkManager _manager;
    private NetworkSwitchManagementUI _ui;
    private NetworkedSwitch _switch;
    private int _lastCommand;
    private void Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-networkshift-probe");
        if (index < 0 || index + 1 >= args.Length) return;
        _folder = args[index + 1];
        DontDestroyOnLoad(gameObject);
        StartCoroutine(Run());
    }
    private T SceneComponent<T>() where T : Component
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects())
            {
                T component = root.GetComponentInChildren<T>(true);
                if (component != null) return component;
            }
        return null;
    }
    private IEnumerator Run()
    {
        _manager = NetworkManager.Singleton;
        if (!_manager.NetworkConfig.Prefabs.Contains(workstationPrefab)) _manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = workstationPrefab });
        if (!_manager.NetworkConfig.Prefabs.Contains(switchPrefab)) _manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = switchPrefab });
        _manager.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",17779);
        _manager.StartClient();
        float deadline = Time.realtimeSinceStartup + 40;
        while (!_manager.IsConnectedClient || _manager.LocalClient.PlayerObject == null)
        {
            if (Time.realtimeSinceStartup > deadline) { File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Client connection timed out"); Application.Quit(); yield break; }
            yield return null;
        }
        while (_switch == null || !_switch.IsPortStateReady || _ui == null)
        {
            _switch = _manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkedSwitch>()).FirstOrDefault(s=>s!=null && s.GetComponent<NetworkedDevice>().DeviceId=="SW-001");
            _ui = SceneComponent<NetworkSwitchManagementUI>();
            if (Time.realtimeSinceStartup > deadline) { File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Client switch/UI missing"); Application.Quit(); yield break; }
            yield return null;
        }
        NetworkObject player = _manager.LocalClient.PlayerObject;
        player.transform.position = _switch.transform.position + new Vector3(0,1,-2);
        yield return new WaitForSecondsRealtime(.5f);
        _ui.Open(_switch,player);
        bool blocked = !player.GetComponent<PlayerMovement>().enabled;
        _ui.Close();
        bool restored = player.GetComponent<PlayerMovement>().enabled;
        _ui.Open(_switch,player);
        File.WriteAllText(Path.Combine(_folder,"ready.txt"),"UI="+_ui.IsOpen+";blocked="+blocked+";restored="+restored);
        _switch.ConnectionResultReceived += (request,id,port,result) => File.WriteAllText(Path.Combine(_folder,"result-"+request+".txt"),result.ToString());
        while (true)
        {
            string path = Path.Combine(_folder,"command.txt");
            if (File.Exists(path))
            {
                string[] parts = File.ReadAllText(path).Split('|');
                int number;
                if (parts.Length >= 2 && int.TryParse(parts[0],out number) && number > _lastCommand)
                {
                    _lastCommand=number;
                    if (parts[1]=="connect")
                    {
                        ulong deviceId=ulong.Parse(parts[2]);
                        int port=int.Parse(parts[3]);
                        _switch.RequestConnectDevice(deviceId,port,(uint)number);
                    }
                    else if(parts[1]=="snapshot")
                    {
                        _ui.Refresh();
                        var labels=_ui.GetComponentsInChildren<TMPro.TMP_Text>().Select(t=>t.text);
                        int cables=_switch.GetComponentsInChildren<LineRenderer>().Length;
                        File.WriteAllText(Path.Combine(_folder,"snapshot-"+number+".txt"),"port1="+_switch.GetConnectedDevice(1)+";port2="+_switch.GetConnectedDevice(2)+";cables="+cables+";ui="+string.Join("~",labels));
                    }
                    else if(parts[1]=="quit") { _ui.Close(); _manager.Shutdown(); Application.Quit(); yield break; }
                }
            }
            yield return new WaitForSecondsRealtime(.05f);
        }
    }
}

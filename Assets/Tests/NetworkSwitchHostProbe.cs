using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Netcode;
using UnityEngine;

public class NetworkSwitchHostProbe : MonoBehaviour
{
    [SerializeField] private GameObject workstationPrefab;
    [SerializeField] private GameObject switchPrefab;
    private readonly StringBuilder _log = new StringBuilder();
    private readonly Dictionary<uint, SwitchConnectionResult> _results = new Dictionary<uint, SwitchConnectionResult>();
    private NetworkManager _manager;
    private NetworkSwitchManagementUI _ui;
    private NetworkedSwitch _switch;
    private NetworkedDevice _pc;
    private System.Diagnostics.Process _client;
    private string _folder;
    private bool _failed;
    public bool Completed { get; private set; }
    public string Summary { get; private set; }
    public string ScreenshotPath => "Assets/Tests/NetworkSwitchUI.png";
    public void Begin() => StartCoroutine(Run());
    private void Check(bool condition, string message)
    {
        _log.AppendLine((condition ? "PASS: " : "FAIL: ") + message);
        Debug.Log("[Test] " + (condition ? "PASS: " : "FAIL: ") + message);
        if (!condition) _failed=true;
    }
    private T SceneComponent<T>() where T : Component =>
        UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<T>(true)).FirstOrDefault();
    private void RenameDevice(NetworkedDevice device, string id)
    {
        typeof(NetworkedDevice).GetField("deviceId",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(device,id);
        typeof(NetworkedDevice).GetField("displayName",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(device,"QA Workstation "+id);
    }
    private IEnumerator WaitFile(string name, float seconds=12)
    {
        float deadline=Time.realtimeSinceStartup+seconds;
        while(!File.Exists(Path.Combine(_folder,name)) && Time.realtimeSinceStartup<deadline && !_client.HasExited) yield return null;
        Check(File.Exists(Path.Combine(_folder,name)),"Client response "+name+(_client.HasExited?" (process exited)":""));
    }
    private string Read(string name) => File.Exists(Path.Combine(_folder,name)) ? File.ReadAllText(Path.Combine(_folder,name)) : "MISSING";
    private void Command(string command) => File.WriteAllText(Path.Combine(_folder,"command.txt"),command);
    private IEnumerator Run()
    {
        _manager=NetworkManager.Singleton;_ui=SceneComponent<NetworkSwitchManagementUI>();_switch=SceneComponent<NetworkedSwitch>();
        _pc=UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<NetworkedDevice>(true)).Single(d=>d.DeviceId=="PC-001");
        _folder=Path.GetFullPath("Temp/NetworkSwitchQA/Results-"+DateTime.Now.ToString("yyyyMMddHHmmss"));Directory.CreateDirectory(_folder);
        if(!_manager.NetworkConfig.Prefabs.Contains(workstationPrefab)) _manager.NetworkConfig.Prefabs.Add(new NetworkPrefab{Prefab=workstationPrefab});
        if(!_manager.NetworkConfig.Prefabs.Contains(switchPrefab)) _manager.NetworkConfig.Prefabs.Add(new NetworkPrefab{Prefab=switchPrefab});
        _manager.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",17779);
        Check(_manager.StartHost(),"Start Host with existing manager/player/scene");
        yield return new WaitForSecondsRealtime(.5f);
        var player=_manager.LocalClient.PlayerObject;
        player.transform.position=_switch.transform.position+new Vector3(0,1,-2);
        _switch.ConnectionResultReceived+=(request,id,port,result)=>_results[request]=result;
        Check(_switch.PortCount==48 && _switch.IsPortStateReady && _switch.GetConnectedPortCount()==0,"Exactly 48 initialized empty ports");
        _ui.Open(_switch,player);Check(_ui.IsOpen && !player.GetComponent<PlayerMovement>().enabled,"Host UI opens and blocks local movement");
        _ui.Close();Check(player.GetComponent<PlayerMovement>().enabled,"Host Close restores movement");
        player.GetComponentInChildren<Camera>(true).transform.LookAt(_switch.transform.position);
        var keyboard=UnityEngine.InputSystem.Keyboard.current;
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.M));
        yield return new WaitForSecondsRealtime(.3f);
        Check(_ui.IsOpen,"M input opens management through existing player interactor");
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
        yield return new WaitForSecondsRealtime(.1f);
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
        yield return new WaitForSecondsRealtime(.3f);
        Check(!_ui.IsOpen && player.GetComponent<PlayerMovement>().enabled,"Escape input closes management and restores controls");
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
        _ui.Open(_switch,player);
        // Test scalability through existing prefab instances, not a new production office scene.
        var pcs=new List<NetworkedDevice>();
        for(int i=2;i<=21;i++)
        {
            var instance=Instantiate(workstationPrefab);instance.transform.position=_switch.transform.position+new Vector3((i-2)%5*2,0,6+(i-2)/5*2);
            var device=instance.GetComponent<NetworkedDevice>();RenameDevice(device,"PC-"+i.ToString("000"));instance.GetComponent<NetworkObject>().Spawn();pcs.Add(device);
        }
        _ui.Refresh();
        var rows=_ui.GetComponentsInChildren<UnityEngine.UI.Button>().Count(b=>b.name.StartsWith("Workstation_PC-"));
        Check(rows==21,"Workstation list scales to 20 additional spawned PCs: rows="+rows);
        _ui.SelectWorkstation(_pc.NetworkObjectId);_ui.SelectPort(1);_ui.ConfirmConnection();yield return new WaitForSecondsRealtime(.5f);
        Check(_switch.GetConnectedDevice(1)==_pc.NetworkObjectId && _results.TryGetValue(1,out var first) && first==SwitchConnectionResult.Success,"Explicit UI confirmation connects PC-001 to Port 1");
        Check(_switch.GetComponentsInChildren<LineRenderer>().Length==1,"Host cable exists after successful connection");
        _client=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
            FileName=Path.GetFullPath("Temp/NetworkSwitchQA/NetworkShiftQA.exe"),
            Arguments="-batchmode -nographics -networkshift-probe \""+_folder+"\" -logFile \""+Path.Combine(_folder,"client.log")+"\"",
            UseShellExecute=false,CreateNoWindow=true});
        yield return WaitFile("ready.txt",35);
        Check(Read("ready.txt").Contains("UI=True;blocked=True;restored=True"),"Client UI opens/closes, local movement restored: "+Read("ready.txt"));
        if(Read("ready.txt")=="MISSING") { Finish(); yield break; }
        Command("2|snapshot");yield return WaitFile("snapshot-2.txt");string snap=Read("snapshot-2.txt");
        Check(snap.Contains("port1="+_pc.NetworkObjectId+";") && snap.Contains("cables=1") && snap.Contains("Occupied") && snap.Contains("PC-001"),"Late-joining Client sees occupied Port 1, workstation name and cable");
        Command("3|connect|"+_pc.NetworkObjectId+"|3");yield return WaitFile("result-3.txt");
        Check(Read("result-3.txt")=="AlreadyConnected" && _switch.GetConnectedDevice(3)==0,"Client duplicate PC-001 assignment rejected with targeted feedback: "+Read("result-3.txt"));
        Command("4|connect|"+pcs[1].NetworkObjectId+"|2");_switch.RequestConnectDevice(pcs[0].NetworkObjectId,2,101);
        yield return WaitFile("result-4.txt");yield return new WaitForSecondsRealtime(.5f);
        int successes=(_results.TryGetValue(101,out var race) && race==SwitchConnectionResult.Success?1:0)+(Read("result-4.txt")=="Success"?1:0);
        Check(successes==1 && _switch.GetConnectedPortCount()==2,"Competing Host/Client claims on Port 2: exactly one success; host="+race+" client="+Read("result-4.txt"));
        _switch.RequestConnectDevice(pcs[2].NetworkObjectId,48,102);yield return new WaitForSecondsRealtime(.3f);
        Check(_switch.GetConnectedDevice(48)==pcs[2].NetworkObjectId,"Port 48 reachable and cable range supports office devices");
        Command("5|snapshot");yield return WaitFile("snapshot-5.txt");Check(Read("snapshot-5.txt").Contains("cables=3") && Read("snapshot-5.txt").Contains("Occupied 3/48"),"Client panel automatically reflects Host changes and all three cables");
        var second=Instantiate(switchPrefab);second.transform.position=_switch.transform.position+new Vector3(3,0,0);var secondSwitch=second.GetComponent<NetworkedSwitch>();second.GetComponent<NetworkObject>().Spawn();
        SwitchConnectionResult secondResult=SwitchConnectionResult.NotReady;secondSwitch.ConnectionResultReceived+=(r,id,p,o)=>secondResult=o;
        secondSwitch.RequestConnectDevice(_pc.NetworkObjectId,1,110);yield return new WaitForSecondsRealtime(.3f);
        Check(secondResult==SwitchConnectionResult.AlreadyConnected && secondSwitch.GetConnectedPortCount()==0,"Duplicate workstation rejected across different spawned switches");
        _switch.RequestConnectDevice(pcs[3].NetworkObjectId,0,111);_switch.RequestConnectDevice(0,4,112);yield return new WaitForSecondsRealtime(.3f);
        Check(_results[111]==SwitchConnectionResult.InvalidPort && _results[112]==SwitchConnectionResult.InvalidDevice,"Invalid port and empty-sentinel ID rejected without mutation");
        _ui.SelectPort(1);_ui.SelectWorkstation(_pc.NetworkObjectId);_ui.Refresh();Canvas.ForceUpdateCanvases();
        ScreenCapture.CaptureScreenshot(ScreenshotPath);yield return new WaitForSecondsRealtime(.5f);
        Check(File.Exists(ScreenshotPath),"Captured live management UI screenshot");
        var pcRenderer=(Renderer)typeof(NetworkedDevice).GetField("statusIndicator",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(_pc);
        var swRenderer=(Renderer)typeof(NetworkedDevice).GetField("statusIndicator",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(_switch.GetComponent<NetworkedDevice>());
        Check(pcRenderer!=swRenderer && pcRenderer.transform.IsChildOf(_pc.transform),"PC and switch have independent status indicators");
        _pc.NetworkObject.Despawn(false);yield return new WaitForSecondsRealtime(.6f);Check(_switch.GetConnectedDevice(1)==0 && _switch.GetComponentsInChildren<LineRenderer>().Length==2,"Server stale assignment cleanup releases despawned PC and removes cable");
        Command("6|snapshot");yield return WaitFile("snapshot-6.txt");Check(Read("snapshot-6.txt").Contains("port1=0;") && Read("snapshot-6.txt").Contains("cables=2"),"Client receives stale assignment cleanup and cable removal");
        _ui.Close();Check(player.GetComponent<PlayerMovement>().enabled,"Final UI Close restores original player movement");
        Command("7|quit");yield return new WaitForSecondsRealtime(.5f);Finish();
    }
    private void Finish()
    {
        if(_ui!=null)_ui.Close();if(_manager!=null)_manager.Shutdown();
        if(_client!=null && !_client.HasExited) { _client.Kill(); _client.WaitForExit(2000); }
        Summary=(_failed?"FAILED":"PASSED")+"\n"+_log+"Results folder: "+_folder;
        Completed=true;
    }
    private void OnDestroy()
    {
        if(_client!=null && !_client.HasExited) _client.Kill();
    }
}

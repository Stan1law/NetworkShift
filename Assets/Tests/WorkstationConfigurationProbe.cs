using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Netcode;
using UnityEngine;

public class WorkstationConfigurationProbe : MonoBehaviour
{
    [SerializeField] private GameObject workstationPrefab;
    private NetworkManager _manager;
    private WorkstationConfigurationUI _ui;
    private NetworkDeviceConfiguration _pc;
    private NetworkedSwitch _switch;
    private System.Diagnostics.Process _client;
    private string _folder;
    private readonly Dictionary<uint, DeviceConfigurationResult> _results = new Dictionary<uint, DeviceConfigurationResult>();
    private readonly StringBuilder _log = new StringBuilder();
    private bool _failed;
    public bool Completed { get; private set; }
    public string Summary { get; private set; }
    public string ScreenshotPath => "Assets/Tests/WorkstationConfigurationUI.png";
    private T SceneComponent<T>() where T : Component
    {
        for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++)
            foreach(var root in UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects())
            { var component=root.GetComponentInChildren<T>(true); if(component!=null)return component; }
        return null;
    }
    private void Start()
    {
        var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-workstation-probe");
        if(index<0 || index+1>=args.Length)return;
        _folder=args[index+1];DontDestroyOnLoad(gameObject);StartCoroutine(Client());
    }
    public void Begin() => StartCoroutine(Host());
    private void Register()
    {
        _manager=NetworkManager.Singleton;
        if(!_manager.NetworkConfig.Prefabs.Contains(workstationPrefab))_manager.NetworkConfig.Prefabs.Add(new NetworkPrefab{Prefab=workstationPrefab});
        _manager.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",17780);
    }
    private void Check(bool condition,string message)
    {
        _log.AppendLine((condition?"PASS: ":"FAIL: ")+message);Debug.Log("[Test] "+(condition?"PASS: ":"FAIL: ")+message);if(!condition)_failed=true;
    }
    private string Read(string name)=>File.Exists(Path.Combine(_folder,name))?File.ReadAllText(Path.Combine(_folder,name)):"MISSING";
    private void Command(string text)=>File.WriteAllText(Path.Combine(_folder,"command.txt"),text);
    private IEnumerator WaitFile(string name,float seconds=12)
    {
        float deadline=Time.realtimeSinceStartup+seconds;
        while(!File.Exists(Path.Combine(_folder,name)) && Time.realtimeSinceStartup<deadline && !_client.HasExited)yield return null;
        Check(Read(name)!="MISSING","Client response "+name);
    }
    private IEnumerator Save(NetworkDeviceConfiguration device,uint request,string address,string mask="255.255.255.0",string gateway="192.168.10.1",string dns="192.168.10.1")
    {
        device.RequestConfigure(address,mask,gateway,dns,device.Settings.Revision,request);yield return new WaitForSecondsRealtime(.4f);
    }
    private TMPro.TMP_InputField Field(string name)=>(TMPro.TMP_InputField)typeof(WorkstationConfigurationUI).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(_ui);
    private IEnumerator Host()
    {
        _folder=Path.GetFullPath("Temp/WorkstationQA/Results-"+DateTime.Now.ToString("yyyyMMddHHmmss"));Directory.CreateDirectory(_folder);
        Register();_ui=SceneComponent<WorkstationConfigurationUI>();_switch=SceneComponent<NetworkedSwitch>();
        Check(_manager.StartHost(),"Existing Host startup");yield return new WaitForSecondsRealtime(.5f);
        _pc=_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkDeviceConfiguration>()).Single(c=>c!=null&&c.Device.DeviceId=="PC-001");
        _pc.RequestCompleted+=(r,v)=>_results[r]=v;
        var player=_manager.LocalClient.PlayerObject;player.transform.position=_pc.transform.position+new Vector3(0,1,-2);
        player.GetComponentInChildren<Camera>(true).transform.LookAt(_pc.transform.position);
        var keyboard=UnityEngine.InputSystem.Keyboard.current;
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.C));yield return new WaitForSecondsRealtime(.3f);
        Check(_ui.IsOpen&&!player.GetComponent<PlayerMovement>().enabled,"C selects workstation, opens input UI and blocks local movement");
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());yield return new WaitForSecondsRealtime(.1f);
        _pc.RequestTestConnection(10);yield return new WaitForSecondsRealtime(.3f);Check(_results[10]==DeviceConfigurationResult.NotConfigured,"Test rejects unconfigured workstation");
        Field("addressInput").text="192.168.10.100";Field("maskInput").text="255.255.255.0";Field("gatewayInput").text="192.168.10.1";Field("dnsInput").text="192.168.10.1";_ui.Save();yield return new WaitForSecondsRealtime(.4f);
        Check(_pc.Settings.Configured&&_pc.Settings.Address==OfficeAddressing.Network+100&&_results[1]==DeviceConfigurationResult.Saved,"UI Save commits four IPv4 fields on server");
        _pc.RequestTestConnection(11);yield return new WaitForSecondsRealtime(.3f);Check(_results[11]==DeviceConfigurationResult.DeviceOffline,"Test rejects powered-off workstation");
        var swConfig=_switch.GetComponent<NetworkDeviceConfiguration>();Check(swConfig.Settings.Address==OfficeAddressing.Network+2,"Switch has reserved infrastructure address .2");
        var clone=Instantiate(workstationPrefab);clone.transform.position=_pc.transform.position+new Vector3(1,0,0);clone.GetComponent<NetworkObject>().Spawn();var other=clone.GetComponent<NetworkDeviceConfiguration>();other.RequestCompleted+=(r,v)=>_results[r]=v;
        string cloneId=other.Device.DeviceId;Check(cloneId!=_pc.Device.DeviceId,"Copied workstation gets independent unique Device ID");clone.name="Arbitrary Clone Renamed";Check(other.Device.DeviceId==cloneId,"Identity is independent of GameObject/clone names");
        yield return Save(other,20,"192.168.10.100");Check(_results[20]==DeviceConfigurationResult.DuplicateAddress&&!other.Settings.Configured,"Duplicate IP rejected atomically");
        yield return Save(_pc,21,"192.168.10.2");Check(_results[21]==DeviceConfigurationResult.OutsideOfficeRange,"Infrastructure IP cannot be assigned to workstation");
        yield return Save(_pc,22,"192.168.10.101","255.255.255.128");Check(_results[22]==DeviceConfigurationResult.InvalidMask,"Valid syntax but incorrect office mask rejected by server");
        yield return Save(_pc,23,"192.168.10.101","255.255.255.0","192.168.10.254");Check(_results[23]==DeviceConfigurationResult.InvalidGateway,"Incorrect office gateway rejected by server");
        yield return Save(_pc,24,"192.168.10.101","255.255.255.0","192.168.10.1","224.0.0.1");Check(_results[24]==DeviceConfigurationResult.InvalidDns,"Multicast DNS rejected");
        yield return Save(_pc,25,"192.168.10.256");Check(_results[25]==DeviceConfigurationResult.InvalidAddress,"Invalid IPv4 octet rejected");
        player.transform.position=_pc.transform.position+new Vector3(0,1,-2);_pc.Device.RequestTogglePower();yield return new WaitForSecondsRealtime(.3f);
        _pc.RequestTestConnection(26);yield return new WaitForSecondsRealtime(.3f);Check(_results[26]==DeviceConfigurationResult.NoEthernetLink,"Powered workstation without switch port fails link test");
        _switch.RequestConnectDevice(_pc.NetworkObjectId,1);yield return new WaitForSecondsRealtime(.4f);
        _pc.RequestTestConnection(27);yield return new WaitForSecondsRealtime(.3f);Check(_results[27]==DeviceConfigurationResult.SwitchOffline,"Test requires powered connected switch");
        player.transform.position=_switch.transform.position+new Vector3(0,1,-1);_switch.GetComponent<NetworkedDevice>().RequestTogglePower();yield return new WaitForSecondsRealtime(.3f);
        _pc.RequestTestConnection(28);yield return new WaitForSecondsRealtime(.3f);Check(_results[28]==DeviceConfigurationResult.ConnectionPassed,"Simulated test passes valid configuration plus powered Ethernet link");
        _client=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=Path.GetFullPath("Temp/WorkstationQA/NetworkShiftQA.exe"),Arguments="-batchmode -nographics -workstation-probe \""+_folder+"\" -logFile \""+Path.Combine(_folder,"client.log")+"\"",UseShellExecute=false,CreateNoWindow=true});
        yield return WaitFile("ready.txt",35);Check(Read("ready.txt").Contains("ui=True")&&Read("ready.txt").Contains("192.168.10.100")&&Read("ready.txt").Contains("PC-001"),"Late Client sees synchronized identity/configuration and editable panel");
        if(Read("ready.txt")=="MISSING"){Finish();yield break;}
        Command("30|save|"+_pc.NetworkObjectId+"|192.168.10.101|0");yield return WaitFile("result-30.txt");Check(Read("result-30.txt")=="StaleRevision","Client stale revision rejected with requester feedback");
        Command("31|save|"+_pc.NetworkObjectId+"|192.168.10.102|"+_pc.Settings.Revision);other.RequestConfigure("192.168.10.102","255.255.255.0","192.168.10.1","192.168.10.1",other.Settings.Revision,32);
        yield return WaitFile("result-31.txt");yield return new WaitForSecondsRealtime(.4f);
        int wins=(_results[32]==DeviceConfigurationResult.Saved?1:0)+(Read("result-31.txt")=="Saved"?1:0);Check(wins==1,"Competing Host/Client duplicate-IP requests allow exactly one commit");
        Command("33|snapshot");yield return WaitFile("snapshot-33.txt");Check(Read("snapshot-33.txt").Contains("cables=1")&&Read("snapshot-33.txt").Contains("port1="+_pc.NetworkObjectId)&&Read("snapshot-33.txt").Contains("cloneId="+cloneId),"Client retains switch assignment/cable and sees server-assigned clone identity");
        clone.GetComponent<NetworkObject>().Despawn(false);yield return new WaitForSecondsRealtime(.4f);
        Command("34|save|"+_pc.NetworkObjectId+"|192.168.10.102|"+_pc.Settings.Revision);yield return WaitFile("result-34.txt");yield return new WaitForSecondsRealtime(.4f);Check(Read("result-34.txt")=="Saved"&&_pc.Settings.Address==OfficeAddressing.Network+102,"Client changes synchronize to Host; despawn releases IP reservation");
        clone.GetComponent<NetworkObject>().Spawn();yield return new WaitForSecondsRealtime(.3f);Check(other.Device.DeviceId==cloneId,"Device ID stable across instance despawn/respawn");
        player.transform.position=_pc.transform.position+new Vector3(0,1,-2);_ui.Reload();Canvas.ForceUpdateCanvases();ScreenCapture.CaptureScreenshot(ScreenshotPath);yield return new WaitForSecondsRealtime(.5f);
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));yield return new WaitForSecondsRealtime(.3f);Check(!_ui.IsOpen&&player.GetComponent<PlayerMovement>().enabled,"Escape closes new panel and restores movement");
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
        var switchUI=SceneComponent<NetworkSwitchManagementUI>();switchUI.Open(_switch,player);Check(switchUI.IsOpen&&_switch.GetConnectedDevice(1)==_pc.NetworkObjectId&&_switch.GetComponentsInChildren<LineRenderer>().Length==1,"Existing switch management/port/cable regression");switchUI.Close();
        Command("35|quit");yield return new WaitForSecondsRealtime(.5f);Finish();
    }
    private void Finish()
    {
        if(_ui!=null)_ui.Close();if(_manager!=null)_manager.Shutdown();if(_client!=null&&!_client.HasExited){_client.Kill();_client.WaitForExit(2000);}
        Summary=(_failed?"FAILED":"PASSED")+"\n"+_log+"Results: "+_folder;Completed=true;
    }
    private void OnDestroy(){if(_client!=null&&!_client.HasExited)_client.Kill();}
    private IEnumerator Client()
    {
        Register();_manager.StartClient();float deadline=Time.realtimeSinceStartup+40;
        while(!_manager.IsConnectedClient||_manager.LocalClient.PlayerObject==null){if(Time.realtimeSinceStartup>deadline){File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Connection timeout");Application.Quit();yield break;}yield return null;}
        while(_pc==null||_ui==null){_pc=_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkDeviceConfiguration>()).FirstOrDefault(c=>c!=null&&c.Device.DeviceId=="PC-001");_ui=SceneComponent<WorkstationConfigurationUI>();if(Time.realtimeSinceStartup>deadline){File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Device/UI timeout");Application.Quit();yield break;}yield return null;}
        var player=_manager.LocalClient.PlayerObject;player.transform.position=_pc.transform.position+new Vector3(0,1,-2);yield return new WaitForSecondsRealtime(.5f);_ui.Open(_pc,player);
        foreach(var obj in _manager.SpawnManager.SpawnedObjectsList){var config=obj.GetComponent<NetworkDeviceConfiguration>();if(config!=null)config.RequestCompleted+=(r,v)=>File.WriteAllText(Path.Combine(_folder,"result-"+r+".txt"),v.ToString());}
        File.WriteAllText(Path.Combine(_folder,"ready.txt"),"ui="+_ui.IsOpen+";id="+_pc.Device.DeviceId+";ip="+OfficeAddressing.Format(_pc.Settings.Address)+";name="+_pc.Device.DisplayName);
        int last=0;
        while(true){string path=Path.Combine(_folder,"command.txt");if(File.Exists(path)){string[] parts=File.ReadAllText(path).Split('|');int number;if(parts.Length>=2&&int.TryParse(parts[0],out number)&&number>last){last=number;
            if(parts[1]=="save"){var config=_manager.SpawnManager.SpawnedObjects[ulong.Parse(parts[2])].GetComponent<NetworkDeviceConfiguration>();config.RequestConfigure(parts[3],"255.255.255.0","192.168.10.1","192.168.10.1",uint.Parse(parts[4]),(uint)number);}
            else if(parts[1]=="snapshot"){var sw=_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkedSwitch>()).First(s=>s!=null);string ids=string.Join(",",_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkedDevice>()).Where(d=>d!=null&&d.DeviceId!="PC-001"&&d.DeviceType==NetworkDeviceType.Workstation).Select(d=>"cloneId="+d.DeviceId));File.WriteAllText(Path.Combine(_folder,"snapshot-"+number+".txt"),"port1="+sw.GetConnectedDevice(1)+";cables="+sw.GetComponentsInChildren<LineRenderer>().Length+";"+ids);}
            else if(parts[1]=="quit"){_ui.Close();_manager.Shutdown();Application.Quit();yield break;}
        }}yield return new WaitForSecondsRealtime(.05f);}
    }
}

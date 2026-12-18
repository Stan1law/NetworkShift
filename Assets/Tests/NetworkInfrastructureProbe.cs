using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Netcode;
using UnityEngine;

public class NetworkInfrastructureProbe : MonoBehaviour
{
    [SerializeField] private GameObject secondarySwitchPrefab;
    [SerializeField] private GameObject printerPrefab;
    private NetworkManager _manager;
    private NetworkedSwitch _switch;
    private NetworkSwitchManagementUI _ui;
    private NetworkDeviceConfiguration _pc;
    private NetworkedDevice _router;
    private System.Diagnostics.Process _client;
    private string _folder;
    private readonly Dictionary<uint,SwitchConnectionResult> _connections=new Dictionary<uint,SwitchConnectionResult>();
    private readonly Dictionary<uint,DeviceConfigurationResult> _checks=new Dictionary<uint,DeviceConfigurationResult>();
    private readonly StringBuilder _log=new StringBuilder();
    private bool _failed;
    public bool Completed {get;private set;}
    public string Summary {get;private set;}
    public string ScreenshotPath=>"Assets/Tests/InfrastructureUI.png";
    private T SceneComponent<T>() where T:Component
    {
        for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++)foreach(var g in UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects()){
            T c=g.GetComponentInChildren<T>(true);if(c!=null)return c;}return null;
    }
    private void Start(){var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-infrastructure-probe");if(i<0||i+1>=args.Length)return;_folder=args[i+1];DontDestroyOnLoad(gameObject);StartCoroutine(Client());}
    public void Begin()=>StartCoroutine(Host());
    private void Register(){_manager=NetworkManager.Singleton;if(!_manager.NetworkConfig.Prefabs.Contains(secondarySwitchPrefab))_manager.NetworkConfig.Prefabs.Add(new NetworkPrefab{Prefab=secondarySwitchPrefab});_manager.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>().SetConnectionData("127.0.0.1",17781);}
    private void Check(bool ok,string text){if(!ok)_failed=true;_log.AppendLine((ok?"PASS: ":"FAIL: ")+text);Debug.Log("[Test] "+(ok?"PASS: ":"FAIL: ")+text);}
    private string Read(string f)=>File.Exists(Path.Combine(_folder,f))?File.ReadAllText(Path.Combine(_folder,f)):"MISSING";
    private void Command(string c)=>File.WriteAllText(Path.Combine(_folder,"command.txt"),c);
    private IEnumerator WaitFile(string f,float seconds=12){float end=Time.realtimeSinceStartup+seconds;while(!File.Exists(Path.Combine(_folder,f))&&Time.realtimeSinceStartup<end&&!_client.HasExited)yield return null;Check(Read(f)!="MISSING","Client response "+f);}
    private IEnumerator Power(NetworkedDevice device,NetworkObject player){player.transform.position=device.transform.position+new Vector3(0,1,-1);device.RequestTogglePower();yield return new WaitForSecondsRealtime(.3f);}
    private string Snapshot()
    {
        var devices=_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkedDevice>()).Where(d=>d!=null).ToArray();
        string ports=string.Join(",",Enumerable.Range(1,5).Select(p=>p+":"+_switch.GetConnectedDevice(p)));
        string services=string.Join(";",devices.Where(d=>d.GetComponent<NetworkInfrastructureDevice>()!=null).Select(d=>d.DeviceId+"="+d.GetComponent<NetworkInfrastructureDevice>().Availability+"@"+OfficeAddressing.Format(d.GetComponent<NetworkDeviceConfiguration>().Settings.Address)));
        return "ports="+ports+";cables="+_switch.GetComponentsInChildren<LineRenderer>().Length+";gateway="+SimulatedNetworkConnectivity.CheckGateway(_pc)+";"+services;
    }
    private IEnumerator Host()
    {
        _folder=Path.GetFullPath("Temp/InfrastructureQA/Results-"+DateTime.Now.ToString("yyyyMMddHHmmss"));Directory.CreateDirectory(_folder);Register();_ui=SceneComponent<NetworkSwitchManagementUI>();
        Check(_manager.StartHost(),"Existing Host and player startup");yield return new WaitForSecondsRealtime(.5f);
        var devices=_manager.SpawnManager.SpawnedObjectsList.Select(o=>o.GetComponent<NetworkedDevice>()).Where(d=>d!=null).ToArray();
        var ids=new[]{"PC-001","RT-001","FS-001","PR-001","AP-001"};var targets=ids.Select(id=>devices.Single(d=>d.DeviceId==id)).ToArray();_router=targets[1];_pc=targets[0].GetComponent<NetworkDeviceConfiguration>();_switch=devices.Single(d=>d.DeviceId=="SW-001").GetComponent<NetworkedSwitch>();
        _switch.ConnectionResultReceived+=(r,id,p,result)=>_connections[r]=result;_pc.RequestCompleted+=(r,result)=>_checks[r]=result;
        var player=_manager.LocalClient.PlayerObject;player.transform.position=_switch.transform.position+new Vector3(0,1,-1);_ui.Open(_switch,player);Check(_ui.IsOpen&&!player.GetComponent<PlayerMovement>().enabled,"Existing switch UI opens with local controls blocked");
        _ui.SelectWorkstation(targets[0].NetworkObjectId);_ui.SelectPort(1);_ui.ConfirmConnection();yield return new WaitForSecondsRealtime(.3f);Check(_switch.GetConnectedDevice(1)==targets[0].NetworkObjectId,"Connect workstation through UI");
        _pc.RequestConfigure("192.168.10.100","255.255.255.0","192.168.10.1","192.168.10.1",_pc.Settings.Revision,200);yield return new WaitForSecondsRealtime(.3f);Check(_checks[200]==DeviceConfigurationResult.Saved,"Existing workstation IP configuration preserved");
        yield return Power(targets[0],player);yield return Power(_switch.GetComponent<NetworkedDevice>(),player);yield return Power(_router,player);
        Check(SimulatedNetworkConnectivity.CheckGateway(_pc)==DeviceConfigurationResult.RouterNoUplink,"Powered router without physical uplink cannot provide gateway");
        for(int i=1;i<5;i++){player.transform.position=_switch.transform.position+new Vector3(0,1,-1);_ui.SelectWorkstation(targets[i].NetworkObjectId);_ui.SelectPort(i+1);_ui.ConfirmConnection();yield return new WaitForSecondsRealtime(.3f);Check(_switch.GetConnectedDevice(i+1)==targets[i].NetworkObjectId,"Connect "+targets[i].DeviceType+" through existing port confirmation");}
        var expected=new uint[]{1,10,20,3};for(int i=1;i<5;i++){var config=targets[i].GetComponent<NetworkDeviceConfiguration>();Check(config.Settings.Configured&&config.Settings.Address==OfficeAddressing.Network+expected[i-1],targets[i].DeviceType+" receives intended default IP");}
        for(int i=2;i<5;i++)yield return Power(targets[i],player);
        player.transform.position=_switch.transform.position+new Vector3(0,1,-1);yield return new WaitForSecondsRealtime(.3f);
        Check(_switch.GetComponentsInChildren<LineRenderer>().Length==5,"Five cable visuals cover every supported device type");
        for(int i=1;i<5;i++)Check(targets[i].GetComponent<NetworkInfrastructureDevice>().IsAvailable,targets[i].DeviceType+" service available with power/config/uplink");
        Check(targets[2].GetComponent<NetworkInfrastructureDevice>().CanAccessSharedFolder(_pc)&&targets[2].GetComponent<NetworkInfrastructureDevice>().SharedFolderName=="Company Shared","Shared folder metadata and local access eligibility foundation");
        _pc.RequestTestConnection(201);yield return new WaitForSecondsRealtime(.3f);Check(_checks[201]==DeviceConfigurationResult.ConnectionPassed,"Server Test Connection includes workstation, switch and router checks");
        var secondary=Instantiate(secondarySwitchPrefab);secondary.transform.position=_switch.transform.position+new Vector3(2,0,0);var second=secondary.GetComponent<NetworkedSwitch>();secondary.GetComponent<NetworkObject>().Spawn();second.ConnectionResultReceived+=(r,id,p,result)=>_connections[r]=result;
        for(int i=0;i<5;i++){second.RequestConnectDevice(targets[i].NetworkObjectId,1,(uint)(100+i));yield return new WaitForSecondsRealtime(.1f);Check(_connections[(uint)(100+i)]==SwitchConnectionResult.AlreadyConnected,"Cross-switch duplicate rejected for "+targets[i].DeviceType);}
        var extra=Instantiate(printerPrefab);extra.transform.position=_switch.transform.position+new Vector3(0,0,2);extra.GetComponent<NetworkObject>().Spawn();_switch.RequestConnectDevice(extra.GetComponent<NetworkObject>().NetworkObjectId,1,110);yield return new WaitForSecondsRealtime(.3f);Check(_connections[110]==SwitchConnectionResult.PortOccupied,"Occupied port rejects a distinct unassigned printer");extra.GetComponent<NetworkObject>().Despawn();
        _client=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=Path.GetFullPath("Temp/InfrastructureQA/NetworkShiftQA.exe"),Arguments="-batchmode -nographics -infrastructure-probe \""+_folder+"\" -logFile \""+Path.Combine(_folder,"client.log")+"\"",UseShellExecute=false,CreateNoWindow=true});
        yield return WaitFile("ready.txt",35);if(Read("ready.txt")=="MISSING"){Finish();yield break;}string ready=Read("ready.txt");Check(ready.Contains("cables=5")&&ready.Contains("gateway=ConnectionPassed"),"Late Client sees all five port/cable assignments and gateway state");
        for(int i=1;i<5;i++)Check(ready.Contains(ids[i]+"=Available@"+OfficeAddressing.Format(OfficeAddressing.Network+expected[i-1])),"Client sees "+targets[i].DeviceType+" service and IP");
        Command("1|duplicate|"+_router.NetworkObjectId);yield return WaitFile("result-1.txt");Check(Read("result-1.txt")=="AlreadyConnected","Client duplicate gets requester-specific rejection");
        yield return Power(_router,player);_pc.RequestTestConnection(202);yield return new WaitForSecondsRealtime(.3f);Check(_checks[202]==DeviceConfigurationResult.RouterOffline&&!_router.GetComponent<NetworkInfrastructureDevice>().GatewayAvailable,"Powering router off fails gateway test on server");Command("2|snapshot");yield return WaitFile("snapshot-2.txt");Check(Read("snapshot-2.txt").Contains("gateway=RouterOffline")&&Read("snapshot-2.txt").Contains("RT-001=Offline"),"Client sees router-off gateway/service failure");
        yield return Power(_router,player);player.transform.position=_switch.transform.position+new Vector3(0,1,-1);Command("3|snapshot");yield return WaitFile("snapshot-3.txt");Check(Read("snapshot-3.txt").Contains("gateway=ConnectionPassed"),"Client sees router recovery");
        yield return Power(_switch.GetComponent<NetworkedDevice>(),player);Check(SimulatedNetworkConnectivity.CheckGateway(_pc)==DeviceConfigurationResult.SwitchOffline&&!targets[3].GetComponent<NetworkInfrastructureDevice>().PrinterReady,"Switch power gates workstation and infrastructure readiness");yield return Power(_switch.GetComponent<NetworkedDevice>(),player);
        _ui.Refresh();Canvas.ForceUpdateCanvases();ScreenCapture.CaptureScreenshot(ScreenshotPath);yield return new WaitForSecondsRealtime(.5f);
        _ui.Close();Check(player.GetComponent<PlayerMovement>().enabled,"Closing switch UI restores existing player movement");Command("4|quit");yield return new WaitForSecondsRealtime(.5f);Finish();
    }
    private void Finish(){if(_ui!=null)_ui.Close();if(_manager!=null)_manager.Shutdown();if(_client!=null&&!_client.HasExited){_client.Kill();_client.WaitForExit(2000);}Summary=(_failed?"FAILED":"PASSED")+"\n"+_log+"Results: "+_folder;Completed=true;}
    private void OnDestroy(){if(_client!=null&&!_client.HasExited)_client.Kill();}
    private IEnumerator Client()
    {
        Register();_manager.StartClient();float deadline=Time.realtimeSinceStartup+40;
        while(!_manager.IsConnectedClient||_manager.LocalClient.PlayerObject==null){if(Time.realtimeSinceStartup>deadline){File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Connection timeout");Application.Quit();yield break;}yield return null;}
        while(_pc==null||_switch==null){var objects=_manager.SpawnManager.SpawnedObjectsList;_pc=objects.Select(o=>o.GetComponent<NetworkDeviceConfiguration>()).FirstOrDefault(c=>c!=null&&c.Device.DeviceId=="PC-001");_switch=objects.Select(o=>o.GetComponent<NetworkedSwitch>()).FirstOrDefault(s=>s!=null&&s.GetComponent<NetworkedDevice>().DeviceId=="SW-001");if(Time.realtimeSinceStartup>deadline){File.WriteAllText(Path.Combine(_folder,"failure.txt"),"Scene synchronization timeout");Application.Quit();yield break;}yield return null;}
        var player=_manager.LocalClient.PlayerObject;player.transform.position=_switch.transform.position+new Vector3(0,1,-1);yield return new WaitForSecondsRealtime(.8f);_ui=SceneComponent<NetworkSwitchManagementUI>();_ui.Open(_switch,player);_switch.ConnectionResultReceived+=(r,id,p,result)=>File.WriteAllText(Path.Combine(_folder,"result-"+r+".txt"),result.ToString());File.WriteAllText(Path.Combine(_folder,"ready.txt"),Snapshot());int last=0;
        while(true){string path=Path.Combine(_folder,"command.txt");if(File.Exists(path)){string[] parts=File.ReadAllText(path).Split('|');int number;if(parts.Length>=2&&int.TryParse(parts[0],out number)&&number>last){last=number;if(parts[1]=="duplicate")_switch.RequestConnectDevice(ulong.Parse(parts[2]),6,(uint)number);else if(parts[1]=="snapshot"){_ui.Refresh();File.WriteAllText(Path.Combine(_folder,"snapshot-"+number+".txt"),Snapshot());}else if(parts[1]=="quit"){_ui.Close();_manager.Shutdown();Application.Quit();yield break;}}}yield return new WaitForSecondsRealtime(.05f);}
    }
}

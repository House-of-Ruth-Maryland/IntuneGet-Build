using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Snooze;

if(args.Length>0 && args[0]=="--self-test") return SelfTests.Run(args.Skip(1).FirstOrDefault());
if(!OperatingSystem.IsWindows()) {Console.Error.WriteLine("Windows service/gate only; use --self-test for portable logic tests.");return 2;}
if(args.Length==2 && args[0]=="--status" && Guid.TryParseExact(args[1],"D",out _))
{
    try {var reply=await Platform.Call(Platform.UiPrefix+Process.GetCurrentProcess().SessionId,new Request("Status",args[1]));Console.WriteLine(JsonSerializer.Serialize(reply));return reply.Ok?0:1;}
    catch {Console.Error.WriteLine("Trusted session service unavailable");return 1;}
}
if(args.Length==3 && args[0]=="--gate")
{
    bool eligible=false;
    try
    {
        if(Guid.TryParseExact(args[1],"D",out _) && args[2].Length==64 && args[2].All(Uri.IsHexDigit))
        {var reply=await Platform.Call(Platform.GatePipe,new Request("Eligibility",args[1],args[2]));eligible=reply.Ok&&reply.Eligible;}
    }
    catch { /* An unavailable prerequisite is valid false, not an install result. */ }
    Console.WriteLine(eligible?"1":"0");return 0;
}
if(args.Length==1 && args[0]=="--service") {ServiceHost.Run();return 0;}
Console.Error.WriteLine("Usage: --service | --gate <campaign-guid> <manifest-sha256> | --status <campaign-guid> | --self-test [result-file]");return 2;

internal sealed class Engine
{
    readonly StateStore store=new(Path.Combine(Platform.DataRoot,"State"));
    readonly object sync=new();
    public View Handle(Request request,bool gate)
    {
        lock(sync)
        {
            try
            {
                if(!Guid.TryParseExact(request.CampaignId,"D",out _) || (gate?request.Operation!="Eligibility":request.Operation is not ("Status" or "Choose")))
                    throw new InvalidDataException("Invalid operation");
                long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var policy=Platform.LoadPolicy(Path.Combine(Platform.DataRoot,"Policies",request.CampaignId+".json"),now);
                if((gate || request.Operation=="Choose") && request.Digest!=policy.Digest)throw new InvalidDataException("Wrong deployment digest");
                var state=store.Load(policy,now);
                Decisions.Reconcile(policy,state,now);
                if(request.Operation=="Choose")Decisions.Choose(policy,state,request,Math.Max(now,state.LastUtc),TimeZoneInfo.Local);
                store.Save(state); // Durable before replying, including after any reconciliation.
                return Decisions.Get(policy,state,now,TimeZoneInfo.Local);
            }
            catch(Exception e)
            {Log.Write("blocked "+e.GetType().Name+" "+e.Message);return new View {Ok=false,Error="Campaign unavailable or choice no longer valid; contact IT if this persists."};}
        }
    }
    public void Reconcile()
    {
        foreach(var file in Directory.GetFiles(Path.Combine(Platform.DataRoot,"Policies"),"*.json"))
            _=Handle(new Request("Status",Path.GetFileNameWithoutExtension(file)),false);
    }
}

internal static class Log
{
    static readonly object Sync=new();
    public static void Write(string line){try{lock(Sync)File.AppendAllText(Path.Combine(Platform.DataRoot,"service.log"),DateTimeOffset.UtcNow.ToString("o")+" "+line+Environment.NewLine);}catch{/* Service status still records failures. */}}
}

internal static class ServiceHost
{
    static readonly CancellationTokenSource Stop=new();
    static readonly MainDelegate MainCallback=ServiceEntry;
    static readonly HandlerDelegate HandlerCallback=Control;
    static IntPtr statusHandle;
    public static void Run()
    {
        var table=new[]{new ServiceTable {Name=Platform.ServiceName,Main=MainCallback},new ServiceTable()};
        if(!StartServiceCtrlDispatcher(table))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    static void Set(uint state,uint exit=0)
    {
        var status=new Status {Type=0x10,Current=state,Accepted=state==4?1u:0u,Exit=exit,WaitHint=state is 2 or 3?10000u:0u};
        SetServiceStatus(statusHandle,ref status);
    }
    static void ServiceEntry(int count,IntPtr args)
    {
        statusHandle=RegisterServiceCtrlHandler(Platform.ServiceName,HandlerCallback);if(statusHandle==IntPtr.Zero)return;
        Set(2);
        try
        {
            Platform.VerifyAuthenticode(Path.Combine(Platform.InstallRoot,"Snooze.Host.exe"),Platform.ReadTrust().Thumbprint);
            Directory.CreateDirectory(Path.Combine(Platform.DataRoot,"Policies"));
            var engine=new Engine();Set(4);Log.Write("started");
            Work(engine,Stop.Token).GetAwaiter().GetResult();Set(1);Log.Write("stopped");
        }
        catch(Exception e){Log.Write("fatal "+e);Set(1,1);}
    }
    static void Control(uint control){if(control==1){Set(3);Stop.Cancel();}else if(control==4)Set(4);}
    static async Task Work(Engine engine,CancellationToken stop)
    {
        var gate=Serve(Platform.GatePipe,null,engine,stop);
        var sessions=new Dictionary<string,(CancellationTokenSource Cancel,Task Task)>();
        try
        {
            while(!stop.IsCancellationRequested)
            {
                engine.Reconcile();var active=Platform.Sessions().ToDictionary(s=>s.Id+":"+s.LogonSid);
                foreach(var key in sessions.Keys.Except(active.Keys).ToArray())
                {sessions[key].Cancel.Cancel();await sessions[key].Task;sessions[key].Cancel.Dispose();sessions.Remove(key);}
                foreach(var item in active.Where(k=>!sessions.ContainsKey(k.Key)))
                {
                    var cancel=CancellationTokenSource.CreateLinkedTokenSource(stop);
                    sessions.Add(item.Key,(cancel,Serve(Platform.UiPrefix+item.Value.Id,item.Value,engine,cancel.Token)));
                }
                await Task.Delay(5000,stop);
            }
        }
        catch(OperationCanceledException)when(stop.IsCancellationRequested){}
        finally
        {
            foreach(var item in sessions.Values)item.Cancel.Cancel();
            await Task.WhenAll(sessions.Values.Select(x=>x.Task).Append(gate));
            foreach(var item in sessions.Values)item.Cancel.Dispose();
        }
    }
    static async Task Serve(string name,SessionIdentity? session,Engine engine,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe=Platform.Server(name,session?.LogonSid);
                await pipe.WaitForConnectionAsync(stop);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);timeout.CancelAfter(5000);
                bool valid=session is null?Platform.AuthorizeGate(pipe):Platform.AuthorizeUi(pipe,session);
                if(!valid)throw new UnauthorizedAccessException("IPC caller not authorized");
                var request=JsonSerializer.Deserialize<Request>(await Platform.ReadLine(pipe,timeout.Token))??throw new InvalidDataException("Invalid request");
                await Platform.WriteLine(pipe,engine.Handle(request,session is null),timeout.Token);
                await Task.Delay(100,stop); // Bound reconnect throughput per session/endpoint.
            }
            catch(OperationCanceledException)when(stop.IsCancellationRequested){break;}
            catch(Exception e){Log.Write("ipc "+e.GetType().Name);try{await Task.Delay(500,stop);}catch(OperationCanceledException){break;}}
        }
    }
    delegate void MainDelegate(int argc,IntPtr argv);
    delegate void HandlerDelegate(uint control);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct ServiceTable{[MarshalAs(UnmanagedType.LPWStr)]public string? Name;public MainDelegate? Main;}
    [StructLayout(LayoutKind.Sequential)]struct Status{public uint Type,Current,Accepted,Exit,SpecificExit,Checkpoint,WaitHint;}
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool StartServiceCtrlDispatcher([In]ServiceTable[] table);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr RegisterServiceCtrlHandler(string name,HandlerDelegate handler);
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool SetServiceStatus(IntPtr handle,ref Status status);
}

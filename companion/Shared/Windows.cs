using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Snooze;

public sealed record Trust(string Thumbprint);
public static class Platform
{
    public const string ServiceName="IntuneGetSnoozePilot";
    public const string GatePipe="IntuneGetSnoozePilot.Gate.v1";
    public const string UiPrefix="IntuneGetSnoozePilot.Ui.v1.";
    public static readonly string InstallRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"IntuneGetSnoozePilot");
    public static readonly string DataRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"IntuneGetSnoozePilot");
    public static string MachineId => (string?)Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")?.GetValue("MachineGuid")??throw new InvalidDataException("Missing machine identity");
    public static Trust ReadTrust()=>JsonSerializer.Deserialize<Trust>(File.ReadAllText(Path.Combine(InstallRoot,"trust.json")))??throw new InvalidDataException("Missing protected trust configuration");
    public static Policy LoadPolicy(string path,long now)
    {
        var bytes=File.ReadAllBytes(path);
        if (bytes.Length>16384) throw new InvalidDataException("Policy too large");
        using var cert=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(InstallRoot,"policy-signer.cer"));
        if (!string.Equals(cert.Thumbprint,ReadTrust().Thumbprint,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Untrusted policy signer");
        using var rsa=cert.GetRSAPublicKey()??throw new InvalidDataException("Policy signer is not RSA");
        if (!rsa.VerifyData(bytes,Convert.FromBase64String(File.ReadAllText(path+".sig")),HashAlgorithmName.SHA256,RSASignaturePadding.Pss))
            throw new InvalidDataException("Invalid policy signature");
        var p=JsonSerializer.Deserialize<Policy>(bytes)??throw new InvalidDataException("Empty policy");p.Validate();
        if (!string.Equals(p.Audience,MachineId,StringComparison.OrdinalIgnoreCase) || now>p.ValidUntil) throw new InvalidDataException("Policy expired or wrong machine audience");
        if (!string.Equals(Path.GetFileNameWithoutExtension(path),p.CampaignId,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Wrong policy file identity");
        p.Digest=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();return p;
    }
    public static NamedPipeServerStream Server(string name,string? logonSid)
    {
        var security=new PipeSecurity();security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
        if(logonSid is not null)
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(logonSid),PipeAccessRights.ReadData|PipeAccessRights.WriteData|PipeAccessRights.ReadAttributes|PipeAccessRights.Synchronize,AccessControlType.Allow));
        // Never grant anonymous/network or generic write (which can grant pipe-instance creation).
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.FirstPipeInstance,4096,4096,security,HandleInheritability.None,0);
    }
    public static async Task<string> ReadLine(Stream stream,CancellationToken token)
    {
        var bytes=new List<byte>();var one=new byte[1];
        while(bytes.Count<4096)
        {
            int n=await stream.ReadAsync(one.AsMemory(),token);
            if(n==0)throw new EndOfStreamException();if(one[0]==10)return Encoding.UTF8.GetString(bytes.ToArray());bytes.Add(one[0]);
        }
        throw new InvalidDataException("IPC message too large");
    }
    public static async Task WriteLine(Stream stream,object value,CancellationToken token)
    {
        var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)+"\n");
        await stream.WriteAsync(bytes,token);await stream.FlushAsync(token);
    }
    public static async Task<View> Call(string pipeName,Request request)
    {
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var pipe=new NamedPipeClientStream(".",pipeName,PipeAccessRights.ReadData|PipeAccessRights.WriteData|PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous,TokenImpersonationLevel.Identification,HandleInheritability.None);
        await pipe.ConnectAsync(cancel.Token);VerifyServer(pipe);
        await WriteLine(pipe,request,cancel.Token);
        return JsonSerializer.Deserialize<View>(await ReadLine(pipe,cancel.Token))??throw new InvalidDataException("Invalid service reply");
    }
    public static void VerifyServer(NamedPipeClientStream pipe)
    {
        if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out uint actual) || actual==0 || actual!=ServiceProcessId())
            throw new InvalidDataException("Pipe server is not the installed service");
        string expected=Path.GetFullPath(Path.Combine(InstallRoot,"Snooze.Host.exe"));
        // Standard users cannot necessarily open a SYSTEM process. SCM is the authority:
        // its running own-process PID must match the pipe PID, and its protected configuration
        // must name this exact LocalSystem executable/command. No process ACL is loosened.
        VerifyAuthenticode(expected,ReadTrust().Thumbprint);
    }
    public static void VerifyAuthenticode(string path,string thumbprint)
    {
        var file=new WinTrustFile {Size=(uint)Marshal.SizeOf<WinTrustFile>(),Path=path};
        IntPtr ptr=Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFile>());
        try
        {
            Marshal.StructureToPtr(file,ptr,false);
            var data=new WinTrustData {Size=(uint)Marshal.SizeOf<WinTrustData>(),UiChoice=2,UnionChoice=1,File=ptr,ProviderFlags=0x1000};
            Guid action=new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)throw new InvalidDataException("Executable signature is not trusted");
            // Loader accepts certificate encodings, not signed PE files. WinVerifyTrust above validates the PE;
            // this legacy API is used only to extract its publisher for pinning, not to establish trust.
#pragma warning disable SYSLIB0057
            using var extracted=new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            if(!string.Equals(extracted.Thumbprint,thumbprint,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected executable publisher");
        }
        finally{Marshal.DestroyStructure<WinTrustFile>(ptr);Marshal.FreeHGlobal(ptr);}
    }
    public static uint ServiceProcessId()
    {
        IntPtr scm=OpenSCManager(null,null,1);if(scm==IntPtr.Zero)return 0;
        try
        {
            IntPtr service=OpenService(scm,ServiceName,5);if(service==IntPtr.Zero)return 0;
            try
            {
                if(!QueryServiceStatusEx(service,0,out var status,(uint)Marshal.SizeOf<ServiceStatusProcess>(),out _) ||
                    status.Type!=0x10 || status.State!=4)return 0;
                _=QueryServiceConfig(service,IntPtr.Zero,0,out uint needed);
                if(needed<Marshal.SizeOf<ServiceConfig>() || needed>8192)return 0;
                IntPtr buffer=Marshal.AllocHGlobal((int)needed);
                try
                {
                    if(!QueryServiceConfig(service,buffer,needed,out _))return 0;
                    var config=Marshal.PtrToStructure<ServiceConfig>(buffer);
                    string expected="\""+Path.GetFullPath(Path.Combine(InstallRoot,"Snooze.Host.exe"))+"\" --service";
                    if(config.Type!=0x10 || !string.Equals(Marshal.PtrToStringUni(config.BinaryPath),expected,StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(Marshal.PtrToStringUni(config.Account),"LocalSystem",StringComparison.OrdinalIgnoreCase))return 0;
                    return status.ProcessId;
                }
                finally{Marshal.FreeHGlobal(buffer);}
            }
            finally{CloseServiceHandle(service);}
        }
        finally{CloseServiceHandle(scm);}
    }
    public static IReadOnlyList<SessionIdentity> Sessions()
    {
        var rows=new List<SessionIdentity>();
        if(!WTSEnumerateSessions(IntPtr.Zero,0,1,out var sessions,out int count))return rows;
        try
        {
            for(int i=0;i<count;i++)
            {
                var s=Marshal.PtrToStructure<WtsSession>(IntPtr.Add(sessions,i*Marshal.SizeOf<WtsSession>()));
                if(s.State!=0 || s.SessionId==0 || !WTSQueryUserToken((uint)s.SessionId,out var token))continue;
                try
                {
                    using var id=new WindowsIdentity(token);
                    var logon=LogonSid(id);
                    if(id.User is not null && logon is not null)rows.Add(new SessionIdentity(s.SessionId,id.User.Value,logon));
                }
                finally{CloseHandle(token);}
            }
        }
        finally{WTSFreeMemory(sessions);}
        return rows;
    }
    public static bool AuthorizeUi(NamedPipeServerStream pipe,SessionIdentity session)
    {
        if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out uint pid))return false;
        if(Process.GetProcessById((int)pid).SessionId!=session.Id)return false;
        bool valid=false;
        pipe.RunAsClient(()=>{using var caller=WindowsIdentity.GetCurrent(true);valid=caller?.User?.Value==session.UserSid && LogonSid(caller)==session.LogonSid;});
        return valid;
    }
    public static string? LogonSid(WindowsIdentity identity)
    {
        // WindowsIdentity.Groups intentionally excludes logon-ID groups. Ask Windows for
        // TokenLogonSid instead, both when opening a session endpoint and authenticating it.
        var token=identity.AccessToken;
        _=GetTokenInformation(token,28,IntPtr.Zero,0,out uint length);
        if(length<Marshal.SizeOf<TokenGroups>() || length>65536)return null;
        IntPtr buffer=Marshal.AllocHGlobal((int)length);
        try
        {
            if(!GetTokenInformation(token,28,buffer,length,out _) || Marshal.ReadInt32(buffer)!=1)return null;
            var group=Marshal.PtrToStructure<TokenGroups>(buffer).Group;
            if((group.Attributes&0xC0000000)!=0xC0000000 || (group.Attributes&0x10)!=0)return null;
            var sid=new SecurityIdentifier(group.Sid).Value;
            return sid.StartsWith("S-1-5-5-",StringComparison.Ordinal)?sid:null;
        }
        finally{Marshal.FreeHGlobal(buffer);}
    }
    public static bool AuthorizeGate(NamedPipeServerStream pipe)
    {
        bool valid=false;pipe.RunAsClient(()=>{using var id=WindowsIdentity.GetCurrent(true);valid=id?.IsSystem==true;});return valid;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct WinTrustFile{public uint Size;[MarshalAs(UnmanagedType.LPWStr)]public string Path;public IntPtr File,Subject;}
    [StructLayout(LayoutKind.Sequential)]struct WinTrustData{public uint Size;public IntPtr Policy,SiP;public uint UiChoice,RevocationChecks,UnionChoice;public IntPtr File;public uint StateAction;public IntPtr StateData,Url;public uint ProviderFlags,UiContext;}
    [StructLayout(LayoutKind.Sequential)]struct ServiceStatusProcess{public uint Type,State,Controls,Win32Exit,SpecificExit,CheckPoint,WaitHint,ProcessId,Flags;}
    [StructLayout(LayoutKind.Sequential)]struct ServiceConfig{public uint Type,Start,Error;public IntPtr BinaryPath,LoadGroup;public uint Tag;public IntPtr Dependencies,Account,Display;}
    [StructLayout(LayoutKind.Sequential)]struct WtsSession{public int SessionId;public IntPtr StationName;public int State;}
    [StructLayout(LayoutKind.Sequential)]struct SidAndAttributes{public IntPtr Sid;public uint Attributes;}
    [StructLayout(LayoutKind.Sequential)]struct TokenGroups{public uint Count;public SidAndAttributes Group;}
    [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetTokenInformation(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token,int informationClass,IntPtr information,uint length,out uint returned);
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref WinTrustData data);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(IntPtr pipe,out uint pid);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeClientProcessId(IntPtr pipe,out uint pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern IntPtr OpenSCManager(string? machine,string? database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern IntPtr OpenService(IntPtr scm,string name,uint access);
    [DllImport("advapi32.dll")]static extern bool QueryServiceStatusEx(IntPtr service,int level,out ServiceStatusProcess status,uint size,out uint needed);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern bool QueryServiceConfig(IntPtr service,IntPtr config,uint size,out uint needed);
    [DllImport("advapi32.dll")]static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode)]static extern bool WTSEnumerateSessions(IntPtr server,int reserved,int version,out IntPtr sessions,out int count);
    [DllImport("wtsapi32.dll")]static extern bool WTSQueryUserToken(uint session,out IntPtr token);
    [DllImport("wtsapi32.dll")]static extern void WTSFreeMemory(IntPtr memory);
}
public sealed record SessionIdentity(int Id,string UserSid,string LogonSid);

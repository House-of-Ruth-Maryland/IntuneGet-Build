# Test harness only: reduce the current interactive token without creating another account,
# signing in, changing UAC, or granting privileges. No service/install command belongs here.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$CommandLine,[switch]$Wait,[int]$SessionId=-1)
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
public static class RestrictedPilotProcess {
 [StructLayout(LayoutKind.Sequential)] struct SidAndAttributes {public IntPtr Sid;public uint Attributes;}
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup {public uint cb;public string reserved,desktop,title;public uint x,y,cx,cy,xc,yc,fill,flags;public ushort show,reserved2;public IntPtr reservedPtr,input,output,error;}
 [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr process,thread;public uint pid,tid;}
 [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
 [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
 [DllImport("advapi32.dll",SetLastError=true)]static extern bool CreateRestrictedToken(IntPtr existing,uint flags,uint disabledCount,ref SidAndAttributes disabled,uint privileges,IntPtr privilegeList,uint restrictedCount,IntPtr restricted,out IntPtr token);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessAsUser(IntPtr token,string app,StringBuilder command,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo process);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcessWithTokenW(IntPtr token,uint logonFlags,string app,StringBuilder command,uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo process);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint timeout);
 [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr process,out uint code);
 [DllImport("wtsapi32.dll",SetLastError=true)]static extern bool WTSQueryUserToken(uint session,out IntPtr token);
 [DllImport("advapi32.dll",SetLastError=true)]static extern bool SetTokenInformation(IntPtr token,int cls,IntPtr info,uint length);
 [DllImport("userenv.dll",SetLastError=true)]static extern bool CreateEnvironmentBlock(out IntPtr environment,IntPtr token,bool inherit);
 [DllImport("userenv.dll")]static extern bool DestroyEnvironmentBlock(IntPtr environment);
 public static uint Start(string command,bool wait,int session) {
  IntPtr token=IntPtr.Zero,restricted=IntPtr.Zero,sidMemory=IntPtr.Zero,environment=IntPtr.Zero;ProcessInfo process=new ProcessInfo();
  try {
   // The SYSTEM test harness may use the existing console token; it never logs in a new user.
   if(session>0){using(var identity=WindowsIdentity.GetCurrent()){if(!identity.IsSystem)throw new Exception("SYSTEM required for a selected-session test");}if(!WTSQueryUserToken((uint)session,out token))throw new Exception("WTSQueryUserToken: "+Marshal.GetLastWin32Error());}
   else if(!OpenProcessToken(GetCurrentProcess(),0x000b,out token))throw new Exception("OpenProcessToken: "+new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
   var sid=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);var bytes=new byte[sid.BinaryLength];sid.GetBinaryForm(bytes,0);sidMemory=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,sidMemory,bytes.Length);
   var disabled=new SidAndAttributes{Sid=sidMemory};
   if(!CreateRestrictedToken(token,1,1,ref disabled,0,IntPtr.Zero,0,IntPtr.Zero,out restricted))throw new Exception("CreateRestrictedToken: "+new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
   // This disposable token inherited administrator-only defaults for new process objects.
   // Give only SYSTEM and its actual user access to objects it creates. No existing object,
   // desktop, service or filesystem ACL is changed, and removed privileges stay removed.
   using(var identity=new WindowsIdentity(restricted)) {
    var descriptor=new RawSecurityDescriptor("D:P(A;;GA;;;SY)(A;;GA;;;"+identity.User.Value+")");
    var acl=descriptor.DiscretionaryAcl;var aclBytes=new byte[acl.BinaryLength];acl.GetBinaryForm(aclBytes,0);
    IntPtr aclPtr=Marshal.AllocHGlobal(aclBytes.Length),defaultPtr=Marshal.AllocHGlobal(IntPtr.Size);
    try {Marshal.Copy(aclBytes,0,aclPtr,aclBytes.Length);Marshal.WriteIntPtr(defaultPtr,aclPtr);
     if(!SetTokenInformation(restricted,6,defaultPtr,(uint)IntPtr.Size))throw new Exception("Set disposable token defaults: "+Marshal.GetLastWin32Error());
    }finally{Marshal.FreeHGlobal(defaultPtr);Marshal.FreeHGlobal(aclPtr);}
   }
   if(!CreateEnvironmentBlock(out environment,restricted,false))throw new Exception("Create user environment: "+Marshal.GetLastWin32Error());
   var startup=new Startup{cb=(uint)Marshal.SizeOf(typeof(Startup)),desktop="winsta0\\default",flags=1,show=0};
   string directory=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
   if(!CreateProcessAsUser(restricted,null,new StringBuilder(command),IntPtr.Zero,IntPtr.Zero,false,0x08000400,environment,directory,ref startup,out process)) {
    int first=Marshal.GetLastWin32Error();
    if(!CreateProcessWithTokenW(restricted,0,null,new StringBuilder(command),0x08000400,environment,directory,ref startup,out process))throw new Exception("Restricted launch failed (AsUser="+first+", WithToken="+Marshal.GetLastWin32Error()+")");
   }
   if(wait){if(WaitForSingleObject(process.process,60000)!=0)throw new Exception("Restricted test did not finish within 60 seconds");uint code;GetExitCodeProcess(process.process,out code);if(code!=0)throw new Exception("Restricted test exit "+code);}
   return process.pid;
  }finally{if(process.thread!=IntPtr.Zero)CloseHandle(process.thread);if(process.process!=IntPtr.Zero)CloseHandle(process.process);if(environment!=IntPtr.Zero)DestroyEnvironmentBlock(environment);if(restricted!=IntPtr.Zero)CloseHandle(restricted);if(token!=IntPtr.Zero)CloseHandle(token);if(sidMemory!=IntPtr.Zero)Marshal.FreeHGlobal(sidMemory);}
 }
}
'@
[RestrictedPilotProcess]::Start($CommandLine,$Wait.IsPresent,$SessionId)

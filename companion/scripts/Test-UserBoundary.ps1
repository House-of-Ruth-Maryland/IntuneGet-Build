[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CampaignId,[Parameter(Mandatory)][guid]$ReadyCampaignId,[Parameter(Mandatory)][string]$ReadyDigest,
      [string]$ResultPath="$env:PUBLIC\Documents\companion-user-probe.json")
$ErrorActionPreference='Stop'
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
$principal=[Security.Principal.WindowsPrincipal]::new($identity)
if($identity.IsSystem -or $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run as an unelevated signed-in user, never SYSTEM/admin'}
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public static class CompanionServicePermissionProbe {
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr OpenSCManager(string machine,string database,uint access);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr OpenService(IntPtr scm,string name,uint access);
 [DllImport("advapi32.dll")]static extern bool CloseServiceHandle(IntPtr handle);
 public static bool ConfigWriteDenied(){
  IntPtr scm=OpenSCManager(null,null,1);if(scm==IntPtr.Zero)throw new Exception("Cannot query SCM");
  try{IntPtr service=OpenService(scm,"IntuneGetSnoozePilot",2);int error=Marshal.GetLastWin32Error();if(service!=IntPtr.Zero){CloseServiceHandle(service);return false;}return error==5;}
  finally{CloseServiceHandle(scm);}
 }
}
'@
$serviceConfigDenied=[CompanionServicePermissionProbe]::ConfigWriteDenied()
$exe=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot\Snooze.Host.exe'
$before=(& $exe --status $CampaignId.ToString('D'))|ConvertFrom-Json
if(!$before.Ok){throw 'Authenticated user status could not be read'}
$gate=@(& $exe --gate $ReadyCampaignId.ToString('D') $ReadyDigest)
$denied=@{}
foreach($path in @((Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot\user-write-probe'),(Join-Path $env:ProgramData 'IntuneGetSnoozePilot\user-write-probe'))){
    try{[IO.File]::WriteAllText($path,'unexpected user write');$denied[$path]=$false}catch [UnauthorizedAccessException]{$denied[$path]=$true}
}
$session=[Diagnostics.Process]::GetCurrentProcess().SessionId
$pipe=[IO.Pipes.NamedPipeClientStream]::new('.',("IntuneGetSnoozePilot.Ui.v1."+$session),([IO.Pipes.PipeAccessRights]::ReadData -bor [IO.Pipes.PipeAccessRights]::WriteData -bor [IO.Pipes.PipeAccessRights]::Synchronize),[IO.Pipes.PipeOptions]::None,[Security.Principal.TokenImpersonationLevel]::Identification,[IO.HandleInheritability]::None)
try {
    $pipe.Connect(5000);$writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),1024,$true);$writer.AutoFlush=$true
    $reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false),$false,1024,$true)
    $request=@{Operation='Choose';CampaignId=$CampaignId.ToString('D');Digest=$before.Digest;Revision=$before.Revision;Challenge=$before.Challenge;RequestId=[guid]::NewGuid().ToString('D');Action='Execute'}
    $writer.WriteLine(($request|ConvertTo-Json -Compress));$rejected=$reader.ReadLine()|ConvertFrom-Json
}finally{if($reader){$reader.Dispose()};if($writer){$writer.Dispose()};$pipe.Dispose()}
$after=(& $exe --status $CampaignId.ToString('D'))|ConvertFrom-Json
$result=[ordered]@{Unelevated=$true;ReadOwnStatus=$before.Ok;ServiceConfigWriteDenied=$serviceConfigDenied;SystemOnlyGateDenied=($gate.Count -eq 1 -and $gate[0] -eq '0');ProtectedWritesDenied=$denied;InvalidActionRejected=(!$rejected.Ok);ChoicesUnchanged=($before.Choices -eq $after.Choices);ReminderUnchanged=($before.NextPrompt -eq $after.NextPrompt);ReadyUnchanged=($before.Eligible -eq $after.Eligible);Session=$session}
$result|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $ResultPath -Encoding UTF8
if(!$result.ServiceConfigWriteDenied -or !$result.SystemOnlyGateDenied -or $denied.Values -contains $false -or !$result.InvalidActionRejected -or !$result.ChoicesUnchanged -or !$result.ReminderUnchanged -or !$result.ReadyUnchanged){throw 'User boundary test failed'}

[CmdletBinding(SupportsShouldProcess)]
param([switch]$AssignmentsRemoved,[switch]$RemoveEvidence)
$ErrorActionPreference='Stop'
if(!$AssignmentsRemoved){throw 'Confirm all NEW prototype assignments removed and no install is in flight before removing the gate/service. Original legacy pilot is outside this cleanup.'}
if([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18'){throw 'SYSTEM required'}
$install=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot';$data=Join-Path $env:ProgramData 'IntuneGetSnoozePilot'
if(Test-Path (Join-Path $install 'trust.json')){$thumb=(Get-Content (Join-Path $install 'trust.json') -Raw|ConvertFrom-Json).Thumbprint}
if($PSCmdlet.ShouldProcess('Isolated companion prototype','Remove service, binaries and dedicated TEST certificate')){
    $machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
    $run=$null
    try {
        $run=$machine.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run',$true)
        if($run){foreach($name in $run.GetValueNames()){
            if($name -match '^IntuneGetSnoozePilot\.[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'){$run.DeleteValue($name,$false)}
        }}
    } finally {if($run){$run.Dispose()};$machine.Dispose()}
    if(Get-Service IntuneGetSnoozePilot -ErrorAction SilentlyContinue){Stop-Service IntuneGetSnoozePilot;sc.exe delete IntuneGetSnoozePilot|Out-Null}
    Get-Process Snooze.Ui -ErrorAction SilentlyContinue|Where-Object {$_.Path -eq (Join-Path $install 'Snooze.Ui.exe')}|Stop-Process
    if($thumb){foreach($store in @('My','Root','TrustedPublisher')){if(Test-Path "Cert:\LocalMachine\$store\$thumb"){Remove-Item "Cert:\LocalMachine\$store\$thumb"}}}
    if(Test-Path $install){Remove-Item $install -Recurse -Force}
    if($RemoveEvidence -and (Test-Path $data)){Remove-Item $data -Recurse -Force}
}

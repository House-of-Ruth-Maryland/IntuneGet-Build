# Native, noninteractive acceptance on an approved VM. Leaves this campaign enrolled.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CampaignId)
$ErrorActionPreference='Stop'
if([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18'){throw 'SYSTEM required'}
$setter=Join-Path $PSScriptRoot 'Set-PilotLogonStartup.ps1'
$id=$CampaignId.ToString('D')
$state=Join-Path $env:ProgramData ('IntuneGetSnoozePilot\State\'+$id+'.json')
$before=Get-Content $state -Raw|ConvertFrom-Json
$machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
$run=$machine.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run')
$name='IntuneGetSnoozePilot.'+$id
$others=@{}
try {if($run){foreach($n in $run.GetValueNames()){if($n -ne $name){$others[$n]=$run.GetValue($n)}}}}
finally {if($run){$run.Dispose()};$machine.Dispose()}
$passed=[Collections.Generic.List[string]]::new()
& $setter -CampaignId $CampaignId|Out-Null
& $setter -CampaignId $CampaignId|Out-Null
$passed.Add('repeat enrollment succeeds without a choice request')
& $setter -CampaignId $CampaignId -Disable|Out-Null
$machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
$run=$machine.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run')
try {if($run.GetValue($name,$null) -ne $null){throw 'Disable did not remove registration'}}
finally {$run.Dispose();$machine.Dispose()}
$passed.Add('disable removes only the selected enrollment')
$unknown=[guid]::NewGuid()
$rejected=$false
try {& $setter -CampaignId $unknown|Out-Null} catch {$rejected=$true}
if(!$rejected){throw 'Unknown campaign was accepted'}
$passed.Add('unknown unsigned campaign rejected')
& $setter -CampaignId $CampaignId|Out-Null
$machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
$run=$machine.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run')
try {
    $expected='"'+(Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot\Snooze.Ui.exe')+'" --campaign '+$id
    if($run.GetValue($name) -cne $expected){throw 'Wrong command'}
    if($run.GetValue('IntuneGetSnoozePilot.'+$unknown.ToString('D'),$null) -ne $null){throw 'Rejected campaign left a startup entry'}
    $remaining=@($run.GetValueNames()|Where-Object {$_ -ne $name})
    if($remaining.Count -ne $others.Count){throw 'Other registration count changed'}
    foreach($n in $others.Keys){if($run.GetValue($n) -cne $others[$n]){throw 'Another startup registration changed'}}
} finally {$run.Dispose();$machine.Dispose()}
$passed.Add('exact quoted 64-bit Run command and unrelated registrations preserved')
$after=Get-Content $state -Raw|ConvertFrom-Json
foreach($field in 'CampaignId','DeploymentId','PolicyDigest','PolicyRevision','Activated','Choices','NextPrompt','Backoff','Ready','Revision','Challenge','LastRequest','LastAction','ChosenZone'){
    if($before.$field -cne $after.$field){throw "Startup registration changed saved field $field"}
}
$passed.Add('durable choice and eligibility fields unchanged')
[pscustomobject]@{Passed=$passed.Count;Tests=$passed;CampaignId=$id;LeftEnrolled=$true}

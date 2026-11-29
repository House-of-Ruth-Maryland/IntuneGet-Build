[CmdletBinding()]
param([Parameter(Mandatory)][string]$TemplateDirectory,[Parameter(Mandatory)][string]$EligibilityTemplate,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
if([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18'){throw 'SYSTEM pilot build required'}
$c=Get-Content (Join-Path $env:ProgramData 'IntuneGetSnoozePilot\pilot-config.json') -Raw|ConvertFrom-Json
$cert=Get-Item ('Cert:\LocalMachine\My\'+$c.CertificateThumbprint)
if($cert.Subject -ne 'CN=IntuneGet Companion Prototype Test Only'){throw 'Unexpected signer'}
New-Item $OutputDirectory -ItemType Directory -Force|Out-Null
Copy-Item (Join-Path $TemplateDirectory '*') $OutputDirectory -Force
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:anycpu ("/out:"+(Join-Path $OutputDirectory 'HarmlessTarget.exe')) (Join-Path $TemplateDirectory 'Wrapper.cs')
if($LASTEXITCODE -ne 0){throw 'Harmless wrapper compile failed'}
if((Set-AuthenticodeSignature (Join-Path $OutputDirectory 'HarmlessTarget.exe') -Certificate $cert -HashAlgorithm SHA256).Status -ne 'Valid'){throw 'Invalid wrapper signature'}
foreach($name in @('Install.ps1','Uninstall.ps1')){
    $path=Join-Path $OutputDirectory $name
    $s=(Get-Content $path -Raw).Replace('22222222-2222-4222-8222-222222222222',$c.DeploymentId)
    [IO.File]::WriteAllText($path,$s,[Text.UTF8Encoding]::new($true))
    if((Set-AuthenticodeSignature $path -Certificate $cert -HashAlgorithm SHA256).Status -ne 'Valid'){throw 'Invalid harmless target signature'}
}
$s=(Get-Content $EligibilityTemplate -Raw).Replace('11111111-1111-4111-8111-111111111111',$c.CampaignId).Replace('22222222-2222-4222-8222-222222222222',$c.DeploymentId).Replace('aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa',$c.PolicyDigest)
$requirement=Join-Path (Split-Path $OutputDirectory -Parent) 'Eligibility.ps1'
[IO.File]::WriteAllText($requirement,$s,[Text.UTF8Encoding]::new($true))
if((Set-AuthenticodeSignature $requirement -Certificate $cert -HashAlgorithm SHA256).Status -ne 'Valid'){throw 'Invalid requirement signature'}
@{CampaignId=$c.CampaignId;DeploymentId=$c.DeploymentId;Requirement=$requirement;Target=$OutputDirectory;InstallCommand='HarmlessTarget.exe';UninstallCommand='HarmlessTarget.exe --uninstall';DetectionKey=('HKEY_LOCAL_MACHINE\SOFTWARE\IntuneGetCompanionPrototype\'+$c.DeploymentId);DetectionValue='Version';DetectionEquals='1.0.0';RequirementType='Integer';RequirementOperator='Equal';RequirementEquals='1';RunAs='System';OriginalPilotUnchanged=$true}|ConvertTo-Json|Set-Content (Join-Path (Split-Path $OutputDirectory -Parent) 'target-config.json')
& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy AllSigned -File $requirement
if($LASTEXITCODE -ne 0){throw 'Eligibility adapter failed'}

[CmdletBinding()]
param([Parameter(Mandatory)][string]$BundleZip,
      [Parameter(Mandatory)][guid]$CampaignId,
      [Parameter(Mandatory)][guid]$DeploymentId,
      [switch]$EnableLogonStartup)
$ErrorActionPreference='Stop'
if ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18') {throw 'Run only as SYSTEM on the explicitly approved pilot VM.'}
$install=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot'
$data=Join-Path $env:ProgramData 'IntuneGetSnoozePilot'
$stage=Join-Path $env:ProgramData 'HRM-Test\Item114-Companion\stage'
function Protect-Directory([string]$Path,[bool]$UserRead=$false) {
    New-Item -ItemType Directory -Path $Path -Force | Out-Null
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-18'))
    $acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @('S-1-5-18','S-1-5-32-544')) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($sid),'FullControl','ContainerInherit,ObjectInherit','None','Allow'))
    }
    if($UserRead){$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new('S-1-5-32-545'),'ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow'))}
    Set-Acl -LiteralPath $Path -AclObject $acl
}
Protect-Directory $stage
if(Get-Service IntuneGetSnoozePilot -ErrorAction SilentlyContinue){Stop-Service IntuneGetSnoozePilot}
Expand-Archive -LiteralPath $BundleZip -DestinationPath $stage -Force
Protect-Directory $install $true
Protect-Directory $data
Protect-Directory (Join-Path $data 'Policies')
Protect-Directory (Join-Path $data 'State')
$trustPath=Join-Path $install 'trust.json'
if(Test-Path $trustPath){$thumb=(Get-Content $trustPath -Raw|ConvertFrom-Json).Thumbprint;$cert=Get-Item "Cert:\LocalMachine\My\$thumb"}
else {
    $cert=New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=IntuneGet Companion Prototype Test Only' -KeyAlgorithm RSA -KeyLength 3072 -KeyExportPolicy NonExportable -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddDays(14) -Provider 'Microsoft Software Key Storage Provider'
    foreach($name in @('Root','TrustedPublisher')){$store=[Security.Cryptography.X509Certificates.X509Store]::new($name,'LocalMachine');$store.Open('ReadWrite');try{$store.Add($cert)}finally{$store.Close()}}
}
if(!$cert.HasPrivateKey -or $cert.Subject -ne 'CN=IntuneGet Companion Prototype Test Only'){throw 'Unexpected pilot signing identity'}
Copy-Item (Join-Path $stage '*') $install -Recurse -Force
foreach($file in @('Snooze.Host.exe','Snooze.Ui.exe','Snooze.Host.dll','Snooze.Ui.dll','Shared.dll')) {
    $signed=Set-AuthenticodeSignature -FilePath (Join-Path $install $file) -Certificate $cert -HashAlgorithm SHA256
    if($signed.Status -ne 'Valid'){throw "Pilot signature invalid for $file : $($signed.Status)"}
}
@{Thumbprint=$cert.Thumbprint}|ConvertTo-Json|Set-Content $trustPath -Encoding UTF8
Export-Certificate -Cert $cert -FilePath (Join-Path $install 'policy-signer.cer') -Force | Out-Null
$manifest=[ordered]@{Schema=1;CampaignId=$CampaignId.ToString('D');DeploymentId=$DeploymentId.ToString('D');Audience=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Cryptography').MachineGuid;DisplayName='Harmless companion target';Revision=1;Count=3;Days=3;DaysOnly=$false;Cutoff=$null;ValidUntil=[datetimeoffset]::UtcNow.AddDays(7).ToUnixTimeMilliseconds()}
$path=Join-Path $data ('Policies\'+$CampaignId.ToString('D')+'.json')
if(!(Test-Path $path)){
    [IO.File]::WriteAllText($path,($manifest|ConvertTo-Json -Compress),[Text.UTF8Encoding]::new($false))
    $rsa=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    try{$signature=$rsa.SignData([IO.File]::ReadAllBytes($path),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)}finally{$rsa.Dispose()}
    [IO.File]::WriteAllText($path+'.sig',[Convert]::ToBase64String($signature))
}
$digest=(Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
$config=@{CampaignId=$CampaignId.ToString('D');DeploymentId=$DeploymentId.ToString('D');PolicyDigest=$digest;CertificateThumbprint=$cert.Thumbprint;InstallRoot=$install;DataRoot=$data;PrototypeTestCertificate=$true}
$config|ConvertTo-Json|Set-Content (Join-Path $data 'pilot-config.json') -Encoding UTF8
if(!(Get-Service IntuneGetSnoozePilot -ErrorAction SilentlyContinue)) {
    New-Service -Name IntuneGetSnoozePilot -BinaryPathName ('"'+(Join-Path $install 'Snooze.Host.exe')+'" --service') -StartupType Automatic -DisplayName 'IntuneGet snooze isolated prototype' | Out-Null
}
Start-Service IntuneGetSnoozePilot
& (Join-Path $install 'Snooze.Host.exe') --self-test (Join-Path $data 'windows-self-tests.json') | Out-Null
if($LASTEXITCODE -ne 0){throw 'Native Windows logic self-tests failed'}
$config|ConvertTo-Json
Get-Service IntuneGetSnoozePilot|Select-Object Name,Status
if($EnableLogonStartup){
    & (Join-Path $PSScriptRoot 'Set-PilotLogonStartup.ps1') -CampaignId $CampaignId
}
# Logon registration is opt-in and does not launch a UI in an existing session.
# Coordinate the first new sign-in; all signed-in users on this pilot VM are in scope.
# This script does not call Graph, modify Intune assignments, change feature switches, or touch the old pilot.

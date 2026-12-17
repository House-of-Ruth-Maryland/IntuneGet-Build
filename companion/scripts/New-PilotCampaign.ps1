[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CampaignId,[Parameter(Mandatory)][guid]$DeploymentId,
      [ValidateRange(0,1000)][int]$Count=3,[ValidateRange(0,365)][int]$Days=3,
      [Nullable[long]]$Cutoff=$null,[string]$DisplayName='Harmless companion target')
$ErrorActionPreference='Stop'
if([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18'){throw 'SYSTEM required for pilot policy signing'}
$install=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot';$data=Join-Path $env:ProgramData 'IntuneGetSnoozePilot'
$thumb=(Get-Content (Join-Path $install 'trust.json') -Raw|ConvertFrom-Json).Thumbprint
$cert=Get-Item "Cert:\LocalMachine\My\$thumb"
if($cert.Subject -ne 'CN=IntuneGet Companion Prototype Test Only' -or !$cert.HasPrivateKey){throw 'Unexpected pilot signing identity'}
$path=Join-Path $data ('Policies\'+$CampaignId.ToString('D')+'.json')
if(Test-Path $path){throw 'Campaign exists; never overwrite or reset its budget'}
$p=[ordered]@{Schema=1;CampaignId=$CampaignId.ToString('D');DeploymentId=$DeploymentId.ToString('D');Audience=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Cryptography').MachineGuid;DisplayName=$DisplayName;Revision=1;Count=$Count;Days=$Days;DaysOnly=$false;Cutoff=$Cutoff;ValidUntil=[datetimeoffset]::UtcNow.AddDays(7).ToUnixTimeMilliseconds()}
$temp=$path+'.pending'
[IO.File]::WriteAllText($temp,($p|ConvertTo-Json -Compress),[Text.UTF8Encoding]::new($false))
# Framework ARM64 can reject a reloaded certificate's CNG handle as ephemeral. Reopen the
# dedicated persisted machine key instead; never export the key or relax its permissions.
$keyLine=@(certutil.exe -store My $thumb | Select-String '^\s*Key Container = ')
if($keyLine.Count -ne 1){throw 'Cannot identify dedicated persisted pilot key'}
$name=$keyLine[0].Line -replace '^\s*Key Container = ',''
$key=[Security.Cryptography.CngKey]::Open($name,[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider,[Security.Cryptography.CngKeyOpenOptions]::MachineKey)
$rsa=[Security.Cryptography.RSACng]::new($key)
try{$sig=$rsa.SignData([IO.File]::ReadAllBytes($temp),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)}finally{$rsa.Dispose();$key.Dispose()}
$pub=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
try{if(!$pub.VerifyData([IO.File]::ReadAllBytes($temp),$sig,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)){throw 'Pilot signature does not match pinned certificate'}}finally{$pub.Dispose()}
[IO.File]::WriteAllText($path+'.sig',[Convert]::ToBase64String($sig))
Move-Item -LiteralPath $temp -Destination $path
@{CampaignId=$CampaignId.ToString('D');DeploymentId=$DeploymentId.ToString('D');PolicyDigest=(Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()}|ConvertTo-Json

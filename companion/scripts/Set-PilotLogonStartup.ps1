[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CampaignId,[switch]$Disable)
$ErrorActionPreference='Stop'
if([Security.Principal.WindowsIdentity]::GetCurrent().User.Value -ne 'S-1-5-18'){throw 'SYSTEM required on the explicitly approved pilot VM'}
$install=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot'
$data=Join-Path $env:ProgramData 'IntuneGetSnoozePilot'
$id=$CampaignId.ToString('D')
$name='IntuneGetSnoozePilot.'+$id
$key=$null
$machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
try {
    if($Disable){
        $key=$machine.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run',$true)
        if($key){$key.DeleteValue($name,$false)}
        [pscustomobject]@{CampaignId=$id;Enabled=$false}
        return
    }
    # Never accept a user-supplied executable, command, date or policy location.
    # Only SYSTEM can enroll a protected, signed machine-bound campaign.
    $ui=Join-Path $install 'Snooze.Ui.exe'
    $thumb=(Get-Content (Join-Path $install 'trust.json') -Raw|ConvertFrom-Json).Thumbprint
    $signature=Get-AuthenticodeSignature -LiteralPath $ui
    if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $thumb){throw 'UI does not match the protected trusted publisher'}
    $cert=[Security.Cryptography.X509Certificates.X509Certificate2]::new((Join-Path $install 'policy-signer.cer'))
    try {
        if($cert.Thumbprint -ne $thumb){throw 'Policy signer does not match protected trust'}
        $path=Join-Path $data ('Policies\'+$id+'.json')
        $bytes=[IO.File]::ReadAllBytes($path)
        if($bytes.Length -gt 16384){throw 'Policy too large'}
        $rsa=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
        try {
            $sig=[Convert]::FromBase64String([IO.File]::ReadAllText($path+'.sig'))
            if(!$rsa.VerifyData($bytes,$sig,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)){throw 'Invalid campaign signature'}
        } finally {$rsa.Dispose()}
        $policy=[Text.Encoding]::UTF8.GetString($bytes)|ConvertFrom-Json
        $audience=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Cryptography').MachineGuid
        if($policy.Schema -ne 1 -or $policy.CampaignId -ne $id -or $policy.Audience -ne $audience -or
           $policy.ValidUntil -le [datetimeoffset]::UtcNow.ToUnixTimeMilliseconds()){throw 'Campaign identity, audience or validity rejected'}
    } finally {$cert.Dispose()}
    $command='"'+$ui+'" --campaign '+$id
    if($command.Length -gt 260){throw 'Logon command exceeds Windows Run limit'}
    # Explorer starts HKLM Run entries as the signed-in user, never SYSTEM/elevated.
    # The UI still authenticates the service and requests the existing saved status.
    $key=$machine.CreateSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Run',$true)
    $key.SetValue($name,$command,[Microsoft.Win32.RegistryValueKind]::String)
    if($key.GetValue($name) -cne $command){throw 'Logon registration readback mismatch'}
    [pscustomobject]@{CampaignId=$id;Enabled=$true;ValueName=$name;Command=$command}
} finally {if($key){$key.Dispose()};$machine.Dispose()}

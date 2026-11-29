# Prototype requirement adapter. Packaging replaces both synthetic identities and the digest.
# Intune: system context, 64-bit, Integer output Equals 1. Genuine target detection remains separate.
$ErrorActionPreference='Stop'
$campaign='11111111-1111-4111-8111-111111111111'
$digest='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
$targetKey='SOFTWARE\IntuneGetCompanionPrototype\22222222-2222-4222-8222-222222222222'
try {
    $root=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry64')
    try {
        $entry=$root.OpenSubKey($targetKey)
        if($entry){try{if($entry.GetValue('Version') -eq '1.0.0'){Write-Output '1';exit 0}}finally{$entry.Dispose()}}
    }finally{$root.Dispose()}
    $exe=Join-Path $env:ProgramFiles 'IntuneGetSnoozePilot\Snooze.Host.exe'
    if(!(Test-Path -LiteralPath $exe)){Write-Output '0';exit 0}
    $answer=@(& $exe --gate $campaign $digest)
    if($LASTEXITCODE -eq 0 -and $answer.Count -eq 1 -and $answer[0] -ceq '1'){Write-Output '1'}else{Write-Output '0'}
}catch{Write-Output '0'}
exit 0

$ErrorActionPreference='Stop'
$key='SOFTWARE\IntuneGetCompanionPrototype\22222222-2222-4222-8222-222222222222'
$root=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry64')
try{
    $entry=$root.CreateSubKey($key)
    try{$entry.SetValue('Version','1.0.0',[Microsoft.Win32.RegistryValueKind]::String);$entry.SetValue('InstalledAtUtc',[datetimeoffset]::UtcNow.ToString('o'),[Microsoft.Win32.RegistryValueKind]::String)}finally{$entry.Dispose()}
}finally{$root.Dispose()}
# This marker is the entire harmless target installation, not detection for a staged real app.
exit 0

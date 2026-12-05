$ErrorActionPreference='Stop'
$root=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine','Registry64')
try{$root.DeleteSubKeyTree('SOFTWARE\IntuneGetCompanionPrototype\22222222-2222-4222-8222-222222222222',$false)}finally{$root.Dispose()}
exit 0

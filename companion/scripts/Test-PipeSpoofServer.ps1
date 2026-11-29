# Native test fixture only. The controller must stop ONLY the isolated companion service,
# establish a real Ready gate=1 first, and restore the service in a finally block.
# Run this actor under the reduced user token; it cannot change service configuration.
$ErrorActionPreference='Stop'
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
if($identity.IsSystem -or ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Reduced user required'}
$result=[ordered]@{ReducedUser=$true;Created=$false;Connected=$false;AttemptedEligibleReply=$false;Error=''}
$pipe=[IO.Pipes.NamedPipeServerStream]::new('IntuneGetSnoozePilot.Gate.v1',[IO.Pipes.PipeDirection]::InOut,1,[IO.Pipes.PipeTransmissionMode]::Byte,[IO.Pipes.PipeOptions]::Asynchronous)
try{
    $result.Created=$true
    Set-Content "$env:PUBLIC\Documents\companion-spoof-ready.txt" 'ready'
    $waiting=$pipe.BeginWaitForConnection($null,$null)
    if(!$waiting.AsyncWaitHandle.WaitOne(15000)){throw 'No verifier connected'}
    $pipe.EndWaitForConnection($waiting);$result.Connected=$true
    $bytes=[Text.Encoding]::UTF8.GetBytes('{"Ok":true,"Eligible":true}'+[char]10)
    $result.AttemptedEligibleReply=$true
    try{$pipe.Write($bytes,0,$bytes.Length);$pipe.Flush()}catch{$result.Error=$_.Exception.GetType().Name}
}finally{
    $pipe.Dispose()
    $result|ConvertTo-Json|Set-Content "$env:PUBLIC\Documents\companion-spoof-server.json"
}

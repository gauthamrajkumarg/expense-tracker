param([Parameter(Mandatory=$true)][string]$Dotnet, [Parameter(Mandatory=$true)][string]$Mongod, [Parameter(Mandatory=$true)][string]$ScratchRoot, [int]$Port = 27049)
$ErrorActionPreference='Stop'
$probeRoot=Join-Path $ScratchRoot ('task4-restart-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probeRoot | Out-Null
New-Item -ItemType Directory -Path (Join-Path $probeRoot 'data') | Out-Null
$harness=Join-Path $PSScriptRoot 'bin/Debug/net10.0/ExpenseTracker.ImportRestartProbe.dll'
$db='task4_restart_'+[Guid]::NewGuid().ToString('N')
$marker=Join-Path $probeRoot 'committed.txt'
$firstSummary=Join-Path $probeRoot 'first.txt'
$finalSummary=Join-Path $probeRoot 'final.txt'
$mongoProcess=$null
$firstProcess=$null
$recoveryProcess=$null
try {
  $mongoProcess=Start-Process -FilePath $Mongod -ArgumentList @('--dbpath',('"'+(Join-Path $probeRoot 'data')+'"'),'--port',$Port,'--bind_ip','127.0.0.1','--replSet','task4restart','--logpath',('"'+(Join-Path $probeRoot 'mongo.log')+'"'),'--quiet') -WindowStyle Hidden -PassThru
  Start-Sleep -Seconds 2
  if ($mongoProcess.HasExited) { throw 'Isolated database failed to start.' }
  $firstProcess=Start-Process -FilePath $Dotnet -ArgumentList @(('"'+$harness+'"'),'first',$Port,$db,('"'+$marker+'"'),('"'+$firstSummary+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $probeRoot 'first-out.txt') -RedirectStandardError (Join-Path $probeRoot 'first-error.txt')
  for($i=0;$i -lt 40 -and !(Test-Path $firstSummary) -and !$firstProcess.HasExited;$i++){ Start-Sleep -Seconds 1 }
  if (!(Test-Path $firstSummary)) { throw 'First worker checkpoint failed.' }
  Get-Content $firstSummary
  Stop-Process -Id $firstProcess.Id -Force
  $recoveryProcess=Start-Process -FilePath $Dotnet -ArgumentList @(('"'+$harness+'"'),'recover',$Port,$db,('"'+$marker+'"'),('"'+$finalSummary+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $probeRoot 'recover-out.txt') -RedirectStandardError (Join-Path $probeRoot 'recover-error.txt')
  for($i=0;$i -lt 110 -and !$recoveryProcess.HasExited;$i++){ Start-Sleep -Seconds 1 }
  if (!$recoveryProcess.HasExited) { throw 'Recovery timed out.' }
  if ($recoveryProcess.ExitCode -ne 0 -or !(Test-Path $finalSummary)) { throw 'Recovery verification failed.' }
  Get-Content $finalSummary
  'Probe PASS: real worker killed after a committed row and renewed server lease; fresh process recovered after lease expiry.'
  'Probe evidence directory: '+$probeRoot
} finally {
  foreach($taskProcess in @($firstProcess,$recoveryProcess,$mongoProcess)) { if($null -ne $taskProcess -and !$taskProcess.HasExited) { Stop-Process -Id $taskProcess.Id -Force } }
}

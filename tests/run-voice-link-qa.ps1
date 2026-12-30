# Windows-only isolated test. Run after test.cmd; no user cache is accessed.
$ErrorActionPreference='Stop'
$base=(Resolve-Path .\dist).Path
$fixture=Join-Path $base ('voice-link-'+[Guid]::NewGuid().ToString('N'))
$root=Join-Path $fixture 'root'
$target=Join-Path $fixture 'target'
New-Item -ItemType Directory -Force $root,$target | Out-Null
$sentinel=Join-Path $target 'sentinel.txt'
[IO.File]::WriteAllText($sentinel,'synthetic untouched target')
$hash=(Get-FileHash -LiteralPath $sentinel).Hash
New-Item -ItemType Junction -Path (Join-Path $root 'voice-profiles') -Target $target | Out-Null
& .\dist\VoiceProfilesQA.exe --reject-link $root
if($LASTEXITCODE){throw 'Voice cache junction test failed'}
if((Get-ChildItem -LiteralPath $target -Force).Count -ne 1 -or (Get-FileHash -LiteralPath $sentinel).Hash -ne $hash){throw 'Linked target modified'}
Write-Output 'PASS separate NTFS target untouched.'

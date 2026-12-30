# Test-only fixtures. Run from repository root with QA binaries in dist.
param([string]$Scenario='success')
$ErrorActionPreference='Stop'
if($Scenario -notin @('success','bad-exe','timeout','recovery','wrong-version')){throw 'unknown scenario'}
$base=(Resolve-Path .\dist).Path
$id=[Guid]::NewGuid().ToString('N')
$root=Join-Path $base ('installer-'+$Scenario+'-'+$id)
$install=Join-Path $root 'app'
$profile=Join-Path $root 'profile'
$updates=Join-Path $profile 'updates'
New-Item -ItemType Directory -Force $updates | Out-Null
$oldZip=Join-Path $root 'old.zip'
$newZip=Join-Path $updates 'ChatVoice-Studio-v1.0.0-rc.15-Windows-x64.zip'
$oldExe=Join-Path $base 'QA-old.exe';$nextExe=Join-Path $base 'QA-new.exe'
if($Scenario -eq 'wrong-version'){$nextExe=$oldExe}
if($Scenario -eq 'bad-exe'){$nextExe=Join-Path $root 'invalid-exe.txt';[IO.File]::WriteAllText($nextExe,'synthetic invalid executable')}
& (Join-Path $base 'InstallerQA.exe') --package $oldZip 1 $oldExe
if($LASTEXITCODE){throw 'old package failed'}
& (Join-Path $base 'InstallerQA.exe') --package $newZip 2 $nextExe
if($LASTEXITCODE){throw 'new package failed'}
& (Join-Path $base 'InstallerQA.exe') --extract $oldZip $install
if($LASTEXITCODE){throw 'extract fixture failed'}
$loose=Join-Path $install 'voices\qa-private.cvqvoice'
[IO.File]::WriteAllText($loose,'synthetic private fixture; no real user data')
$looseHash=(Get-FileHash -LiteralPath $loose).Hash
$oldSha=(Get-FileHash (Join-Path $install 'ChatVoiceStudio.exe')).Hash
$oldManifest=(Get-FileHash (Join-Path $install 'SHA256SUMS.txt')).Hash
[IO.File]::WriteAllText((Join-Path $profile 'settings.json'),'{"Version":1,"Provider":"Windows","Enabled":false,"Intake":false,"AutoConnect":false,"WizardDone":true,"TrayOnClose":false,"DailyLimit":0,"MonthlyLimit":0}')
[IO.File]::WriteAllText((Join-Path $profile 'vault.dat'),'QA only, must remain unchanged')
[IO.File]::WriteAllText((Join-Path $profile 'usage.json'),'QA only, must remain unchanged')
$vault=(Get-FileHash (Join-Path $profile 'vault.dat')).Hash
$ledger=(Get-FileHash (Join-Path $profile 'usage.json')).Hash
if($Scenario -eq 'recovery'){
 $env:CHATVOICE_INSTALLER_QA_ID=$id;$env:CHATVOICE_INSTALLER_QA_ROOT=$root
 try{ & (Join-Path $base 'InstallerQA.exe') --prepare-crash $newZip $install; if($LASTEXITCODE){throw 'partial update fixture failed'} }
 finally{Remove-Item Env:\CHATVOICE_INSTALLER_QA_ID,Env:\CHATVOICE_INSTALLER_QA_ROOT -ErrorAction SilentlyContinue}
}
& (Join-Path $base 'InstallerProcessQA.exe') (Join-Path $install 'ChatVoiceStudio.exe') $root $Scenario $id
if($LASTEXITCODE){throw "process QA failed, fixture: $root"}
$expected=if($Scenario -eq 'success'){(Get-FileHash $nextExe).Hash}else{$oldSha}
if((Get-FileHash (Join-Path $install 'ChatVoiceStudio.exe')).Hash -ne $expected){throw 'EXE digest mismatch'}
if((Get-FileHash -LiteralPath $loose).Hash -ne $looseHash){throw 'Private voice changed'}
if(Test-Path (Join-Path $install '.chatvoice-update.pending')){throw 'pending marker remains'}
if((Get-FileHash (Join-Path $profile 'vault.dat')).Hash -ne $vault -or (Get-FileHash (Join-Path $profile 'usage.json')).Hash -ne $ledger){throw 'fixture secrets or ledger changed'}
$c=Get-Content (Join-Path $profile 'settings.json') -Raw | ConvertFrom-Json
if($c.Provider -ne 'Windows' -or $c.AutoConnect -or $c.DailyLimit -ne 0 -or $c.MonthlyLimit -ne 0 -or $c.Enabled){throw 'fixture settings changed unexpectedly'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$verifyZip=if($Scenario -eq 'success'){$newZip}else{$oldZip}
$z=[IO.Compression.ZipFile]::OpenRead($verifyZip)
try{
 $reader=[IO.StreamReader]::new($z.GetEntry('SHA256SUMS.txt').Open())
 try{$manifest=$reader.ReadToEnd()}finally{$reader.Dispose()}
 foreach($line in $manifest.Split([char]10)){
  if(!$line){continue}
  $parts=$line -split '  ',2;$path=Join-Path $install $parts[1]
  if((Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -ne $parts[0]){throw "Installed fixture hash mismatch: $($parts[1])"}
 }
}finally{$z.Dispose()}
Write-Output ("PASS isolated native process scenario: "+$Scenario+"; exact target hashes, marker removed, no private access; fixture="+$root)

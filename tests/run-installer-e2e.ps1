# Isolated Windows-only end-to-end harness. Run from repository root after build.cmd.
# All QA-only entry points are omitted from ordinary production builds.
$ErrorActionPreference='Stop'
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$speech=(Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter System.Speech.dll -Recurse | Select-Object -First 1).FullName
$refs=@('/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Security.dll','/r:System.Net.Http.dll','/r:System.IO.Compression.dll','/r:System.Web.Extensions.dll','/r:System.Xml.dll',"/r:$speech",'/r:lib\sherpa-onnx.dll')
& $csc /nologo /target:exe /platform:x64 /define:QA /main:ChatVoice.InstallerQA /out:dist\InstallerQA.exe @refs src\*.cs tests\InstallerQA.cs
if($LASTEXITCODE){throw 'installer QA compile failed'}
foreach($version in @('old','new')){
 $defines=if($version -eq 'old'){'QA'}else{'QA,QA_NEXT'}
 & $csc /nologo /target:winexe /platform:x64 "/define:$defines" /main:ChatVoice.Program "/out:dist\QA-$version.exe" /win32manifest:app.manifest /win32icon:assets\chatvoice.ico /resource:assets\chatvoice.ico,ChatVoice.Assets.Brand.ico @refs src\*.cs
 if($LASTEXITCODE){throw 'QA EXE compile failed'}
}
& $csc /nologo /target:exe /platform:x64 /out:dist\InstallerProcessQA.exe tests\InstallerProcessQA.cs
if($LASTEXITCODE){throw 'harness compile failed'}
foreach($scenario in @('success','bad-exe','timeout','recovery','wrong-version')){ & .\tests\installer-e2e.ps1 $scenario; if($LASTEXITCODE){throw "$scenario failed"} }
$base=(Resolve-Path .\dist).Path
$dir=Join-Path $base ('reparse-test-'+[Guid]::NewGuid().ToString('N'))
$target=Join-Path $dir 'target'
New-Item -ItemType Directory -Force $target | Out-Null
$link=Join-Path $dir 'junction'
New-Item -ItemType Junction -Path $link -Target $target | Out-Null
& .\dist\InstallerQA.exe --reject-link $link
if($LASTEXITCODE){throw 'reparse test failed'}
Write-Output 'All isolated process update/recovery cases passed.'

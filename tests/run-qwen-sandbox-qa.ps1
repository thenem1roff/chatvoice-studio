
# Isolated Windows AppContainer test; no NVIDIA model, no external network, no user profile.
$ErrorActionPreference='Stop'
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if(!(Test-Path -LiteralPath 'dist')){New-Item -ItemType Directory -Path 'dist'|Out-Null}
& $csc /nologo /target:exe /platform:x64 /main:ChatVoice.QwenSandboxQA /out:dist\QwenSandboxQA.exe src\QwenSandbox.cs tests\QwenSandboxQA.cs
if($LASTEXITCODE){throw 'sandbox QA compile failed'}
& .\dist\QwenSandboxQA.exe
if($LASTEXITCODE){throw 'sandbox QA failed'}

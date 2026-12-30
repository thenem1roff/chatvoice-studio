@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo Windows 11 x64 .NET Framework 4.8 required.& exit /b 2)
set "SPEECH=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\System.Speech.dll"
if not exist "%SPEECH%" for /f "delims=" %%A in ('where /r "%WINDIR%\Microsoft.NET\assembly\GAC_MSIL\System.Speech" System.Speech.dll 2^>nul') do set "SPEECH=%%A"
if not exist "%SPEECH%" (echo System.Speech.dll not found.& exit /b 3)
if not exist dist mkdir dist
copy /y lib\*.dll dist\ >nul
set "REF=/r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Net.Http.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /r:System.Xml.dll"
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /out:dist\CoreQA.exe %REF% src\Core.cs src\SafetyDictionary.cs src\SafetyCatalogData.cs tests\CoreQA.cs
if errorlevel 1 exit /b 1
dist\CoreQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /out:dist\DictionaryQA.exe %REF% src\Core.cs src\SafetyDictionary.cs src\SafetyCatalogData.cs tests\DictionaryQA.cs
if errorlevel 1 exit /b 1
dist\DictionaryQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /define:QA /main:ChatVoice.ProtocolQA /out:dist\ProtocolQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\ProtocolQA.cs
if errorlevel 1 exit /b 1
dist\ProtocolQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /define:QA /main:ChatVoice.UpdateQA /out:dist\UpdateQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\UpdateQA.cs
if errorlevel 1 exit /b 1
dist\UpdateQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /define:QA /main:ChatVoice.InstallerQA /out:dist\InstallerQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\InstallerQA.cs
if errorlevel 1 exit /b 1
dist\InstallerQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /main:ChatVoice.QwenAssetsQA /define:PACK_QA_STANDALONE /out:dist\QwenAssetsQA.exe %REF% /resource:assets\qwen-native-lock.json,ChatVoice.Assets.QwenNativeLock.json src\QwenAssets.cs tests\QwenAssetsQA.cs
if errorlevel 1 exit /b 1
dist\QwenAssetsQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /main:ChatVoice.QwenPcmQA /out:dist\QwenPcmQA.exe src\QwenNativeAbi.cs src\QwenNativeWorker.cs src\QwenPcmStream.cs tests\QwenPcmQA.cs
if errorlevel 1 exit /b 1
dist\QwenPcmQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /main:ChatVoice.QwenNativeBenchQA /out:dist\QwenNativeBenchQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\QwenNativeBenchQA.cs
if errorlevel 1 exit /b 1
dist\QwenNativeBenchQA.exe
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /main:ChatVoice.QwenVoiceCatalogQA /out:dist\QwenVoiceCatalogQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\QwenVoiceCatalogQA.cs
if errorlevel 1 exit /b 1
dist\QwenVoiceCatalogQA.exe
if errorlevel 1 exit /b 1
if not exist voices\Supertonic3\tts.json exit /b 0
xcopy /e /i /y voices dist\voices >nul
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /define:QA /main:ChatVoice.NeuralQA /out:dist\NeuralQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\NeuralQA.cs
if errorlevel 1 exit /b 1
dist\NeuralQA.exe --short %*
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /define:QA /main:ChatVoice.VoiceProfilesQA /out:dist\VoiceProfilesQA.exe %REF% /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs tests\VoiceProfilesQA.cs
if errorlevel 1 exit /b 1
dist\VoiceProfilesQA.exe
exit /b %errorlevel%

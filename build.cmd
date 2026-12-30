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
if exist voices xcopy /e /i /y voices dist\voices >nul
if exist licenses xcopy /e /i /y licenses dist\licenses >nul
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /utf8output /main:ChatVoice.QwenNativeWorker /out:dist\QwenWorker.exe /r:System.dll /r:System.Core.dll src\QwenNativeAbi.cs src\QwenNativeWorker.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:winexe /main:ChatVoice.Program /resource:dist\QwenWorker.exe,ChatVoice.Assets.QwenWorker.exe /resource:assets\qwen-native-lock.json,ChatVoice.Assets.QwenNativeLock.json /resource:assets\qwen-native-LICENSE.txt,ChatVoice.Assets.QwenNativeLicense.txt /resource:assets\qwen-ggml-LICENSE.txt,ChatVoice.Assets.QwenGgmlLicense.txt /resource:assets\qwen-license.txt,ChatVoice.Assets.QwenLicense.txt /platform:x64 /optimize+ /utf8output /win32manifest:app.manifest /win32icon:assets\chatvoice.ico /resource:assets\chatvoice.ico,ChatVoice.Assets.Brand.ico /out:dist\ChatVoiceStudio.exe /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Net.Http.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:"%SPEECH%" /r:lib\sherpa-onnx.dll src\*.cs
exit /b %errorlevel%

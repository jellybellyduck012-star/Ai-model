@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The Windows .NET Framework 4.x compiler is missing.
  exit /b 1
)
if not exist "build" mkdir "build"
if exist "build\weights.bin" del "build\weights.bin"
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; $f=[IO.File]::Create((Join-Path (Get-Location) 'build\weights.bin')); try { Get-ChildItem model\weights-*.bin | Sort-Object Name | ForEach-Object { $s=$_.OpenRead(); try {$s.CopyTo($f)} finally {$s.Dispose()} } } finally {$f.Dispose()}; if ((Get-Item build\weights.bin).Length -eq 0) {throw 'Missing weights'}"
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /out:build\Ai-model.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /resource:model\config.json,AiModel.Config /resource:build\weights.bin,AiModel.Weights src\NativeModel.cs src\ChatWindow.cs src\Tests.cs
if errorlevel 1 exit /b 1
start "" /wait "build\Ai-model.exe" --self-test
if errorlevel 1 (
  if exist self-test-error.txt type self-test-error.txt
  exit /b 1
)
echo Built and tested build\Ai-model.exe

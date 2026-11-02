$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
  & "$PSScriptRoot\build.ps1" -Test
  $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /define:UNINSTALLER /win32icon:release\app.ico /out:release\Uninstall.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Setup.cs
  if($LASTEXITCODE -ne 0){throw 'Uninstaller build failed'}
  Copy-Item -LiteralPath 'README.md' -Destination 'release\README.md'
  Compress-Archive -LiteralPath 'release\CodexNotice.exe','release\CodexNotice.exe.config','release\Uninstall.exe','release\README.md' -DestinationPath 'release\payload.zip' -Force
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /win32icon:release\app.ico /out:release\CodexNotice-Setup-1.0.2-x64.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /resource:release\payload.zip,payload src\Setup.cs
  if($LASTEXITCODE -ne 0){throw 'Installer build failed'}
  Get-FileHash -LiteralPath 'release\CodexNotice-Setup-1.0.2-x64.exe' -Algorithm SHA256 | ForEach-Object {"$($_.Hash.ToLowerInvariant())  CodexNotice-Setup-1.0.2-x64.exe"} | Set-Content -LiteralPath 'release\SHA256SUMS.txt' -Encoding ascii
  Get-Item -LiteralPath 'release\CodexNotice.exe','release\CodexNotice-Setup-1.0.2-x64.exe' | Select-Object Name,Length
} finally {Pop-Location}

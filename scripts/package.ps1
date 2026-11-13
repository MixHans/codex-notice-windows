$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
  if(!(Test-Path -LiteralPath 'release')){New-Item -ItemType Directory -Path 'release'|Out-Null}
  & node --test tests\deepseek.test.mjs | Tee-Object -FilePath release\deepseek-tests.txt
  if($LASTEXITCODE -ne 0){throw 'DeepSeek plugin tests failed'}
  & "$PSScriptRoot\build.ps1" -Test
  $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /define:UNINSTALLER /win32icon:release\app.ico /out:release\Uninstall.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Setup.cs
  if($LASTEXITCODE -ne 0){throw 'Uninstaller build failed'}
  Copy-Item -LiteralPath 'README.md' -Destination 'release\README.md'
  Copy-Item -LiteralPath 'release\app.ico' -Destination 'release\CodexNotice-1.0.6.ico'
  Compress-Archive -LiteralPath 'release\CodexNotice.exe','release\CodexNotice.exe.config','release\Uninstall.exe','release\README.md','release\CodexNotice-1.0.6.ico','release\DeepSeekNotice-1.0.5.mjs' -DestinationPath 'release\payload.zip' -Force
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /win32icon:release\app.ico /out:release\CodexNotice-Setup-1.0.6-x64.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /resource:release\payload.zip,payload src\Setup.cs
  if($LASTEXITCODE -ne 0){throw 'Installer build failed'}
  & $compiler /nologo /target:exe /platform:x64 /optimize+ /utf8output /codepage:65001 /out:release\PackageTests.exe /r:release\CodexNotice.exe /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll tests\PackageTests.cs
  if($LASTEXITCODE -ne 0){throw 'Package test build failed'}
  & .\release\PackageTests.exe $taskRoot\release | Tee-Object -FilePath 'release\package-tests.json'
  if($LASTEXITCODE -ne 0){throw 'Package tests failed'}
  Get-FileHash -LiteralPath 'release\CodexNotice-Setup-1.0.6-x64.exe' -Algorithm SHA256 | ForEach-Object {"$($_.Hash.ToLowerInvariant())  CodexNotice-Setup-1.0.6-x64.exe"} | Set-Content -LiteralPath 'release\SHA256SUMS.txt' -Encoding ascii
  Get-Item -LiteralPath 'release\CodexNotice.exe','release\CodexNotice-Setup-1.0.6-x64.exe' | Select-Object Name,Length
} finally {Pop-Location}

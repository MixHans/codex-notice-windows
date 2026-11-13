param([switch]$Test)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
  if(!(Test-Path -LiteralPath 'release')){New-Item -ItemType Directory -Path 'release' | Out-Null}
  $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  $references=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.Core.dll','/r:System.Net.Http.dll')
  $sources=@('src\Core.cs','src\Integration.cs','src\App.cs','src\Icons.cs','src\Windows.cs','src\Editors.cs','src\DeepSeek.cs')
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /win32manifest:src\App.manifest /out:release\CodexNotice.exe @references @sources
  if($LASTEXITCODE -ne 0){throw 'Application build failed'}
  Copy-Item -LiteralPath 'src\App.config' -Destination 'release\CodexNotice.exe.config'
  Copy-Item -LiteralPath 'src\DeepSeekNotice.mjs' -Destination 'release\DeepSeekNotice-1.0.5.mjs'
  if($Test){
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /utf8output /codepage:65001 /win32manifest:src\App.manifest /main:Tests /out:release\Tests.exe @references @sources tests\Tests.cs tests\WindowsTests.cs tests\EditorTests.cs tests\ScopeTests.cs
    if($LASTEXITCODE -ne 0){throw 'Test build failed'}
    Copy-Item -LiteralPath 'src\App.config' -Destination 'release\Tests.exe.config'
    & .\release\Tests.exe (Join-Path $taskRoot 'release\dashboard.png') | Tee-Object -FilePath 'release\tests.json'
    if($LASTEXITCODE -ne 0){throw 'Tests failed'}
  }
  $iconProcess=Start-Process -FilePath (Join-Path $taskRoot 'release\CodexNotice.exe') -ArgumentList @('--icon',('"'+(Join-Path $taskRoot 'release\app.ico')+'"')) -WindowStyle Hidden -PassThru -Wait
  if($iconProcess.ExitCode -ne 0){throw 'Icon build failed'}
  & $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 /win32manifest:src\App.manifest /win32icon:release\app.ico /out:release\CodexNotice.exe @references @sources
  if($LASTEXITCODE -ne 0){throw 'Final icon build failed'}
} finally {Pop-Location}

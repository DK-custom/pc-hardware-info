# Сборка: .\build.ps1; с портативным архивом: .\build.ps1 -Zip
param([switch]$Zip)
$ErrorActionPreference = 'Stop'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 `
  /win32icon:"$PSScriptRoot\app.ico" /resource:"$PSScriptRoot\app.ico",app.ico /win32manifest:"$PSScriptRoot\app.manifest" /out:"$PSScriptRoot\PCHardwareInfo.exe" `
  /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Core.dll `
  "$PSScriptRoot\PCHardwareInfo.cs"
if ($LASTEXITCODE) { throw 'Сборка не удалась' }
'Готово: PCHardwareInfo.exe'
if ($Zip) {
  $v = [Diagnostics.FileVersionInfo]::GetVersionInfo("$PSScriptRoot\PCHardwareInfo.exe").FileVersion -replace '\.0$'
  [void][IO.Directory]::CreateDirectory("$PSScriptRoot\dist")
  $out = "$PSScriptRoot\dist\PCHardwareInfo-$v-portable.zip"
  Compress-Archive "$PSScriptRoot\PCHardwareInfo.exe", "$PSScriptRoot\README.md" $out -Force
  "Архив: $out"
}

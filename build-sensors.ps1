# Optional component. Run from a trusted source checkout, without elevation.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dir = Join-Path $PSScriptRoot 'sensors'
New-Item -ItemType Directory -Force $dir | Out-Null
$archive = Join-Path $dir 'LibreHardwareMonitor.zip'
$url = 'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip'
Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $archive
if ((Get-FileHash $archive).Hash -ne '086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001') {
    throw 'Unexpected sensor library checksum'
}
Expand-Archive -LiteralPath $archive -DestinationPath $dir -Force
Copy-Item "$dir\LibreHardwareMonitor.exe.config" "$dir\Probe.exe.config" -Force
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 "/r:$dir\LibreHardwareMonitorLib.dll" "/out:$dir\Probe.exe" Probe.cs
if ($LASTEXITCODE) { throw 'Sensor helper compilation failed' }

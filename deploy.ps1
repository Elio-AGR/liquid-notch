$ErrorActionPreference = "Stop"
$out = "$env:LOCALAPPDATA\LiquidNotch\app"

Get-Process LiquidNotch -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish "$PSScriptRoot\LiquidNotch.csproj" -c Release -r win-x64 --self-contained false -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

Start-Process "$out\LiquidNotch.exe"
Write-Host "Deployed to $out"

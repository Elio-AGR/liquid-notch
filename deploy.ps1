$ErrorActionPreference = "Stop"
$out = "$env:LOCALAPPDATA\LiquidNotch\app"

Get-Process LiquidNotch -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish "$PSScriptRoot\LiquidNotch.csproj" -c Release -r win-x64 --self-contained false -o $out
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# Create/update Start Menu shortcut so LiquidNotch appears in Windows Search
$lnk = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\LiquidNotch.lnk"
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($lnk)
$sc.TargetPath = "$out\LiquidNotch.exe"
$sc.WorkingDirectory = $out
$sc.Description = "LiquidNotch - Dynamic Island for Windows"
$sc.Save()

Start-Process "$out\LiquidNotch.exe"
Write-Host "Deployed to $out"

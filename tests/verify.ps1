[CmdletBinding()]
param(
    [ValidateSet('Matrix','Smoke','All')][string]$Mode = 'All',
    [ValidateRange(1, 10)][int]$Repeat = 1,
    [switch]$CheckInstall
)
$ErrorActionPreference = 'Stop'
$mod = Split-Path -Parent $PSScriptRoot
$dot = if ($env:DOTNET_EXE) { $env:DOTNET_EXE } else { (Get-Command dotnet -ErrorAction Stop).Source }
if ($Mode -ne 'Matrix') {
    & $dot build "$mod\src\BingChart.csproj" -c Release -v:q
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
& $dot build "$PSScriptRoot\BingChart.Tests.csproj" -c Release -v:q
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$arguments = @("$PSScriptRoot\bin\Release\net8.0\BingChart.Tests.dll", $mod)
if ($Mode -eq 'Matrix') { $arguments += 'v2mat' }
if ($Mode -eq 'Smoke') { $arguments += '1' }
if ($Mode -ne 'Matrix') {
    & $dot run --project "$PSScriptRoot\editor\Editor.Tests.csproj" -c Release
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & $dot build "$PSScriptRoot\ui\Studio.Tests.csproj" -c Release -v:q
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & $dot "$PSScriptRoot\ui\bin\Release\net8.0-windows\Studio.Tests.dll" $mod "$env:TEMP\BingChartTest\ui"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
for ($round = 1; $round -le $Repeat; $round++) {
    Write-Host "[$round/$Repeat] $Mode"
    & $dot @arguments
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    if ($CheckInstall) {
        $python = if ($env:PYTHON_EXE) { $env:PYTHON_EXE } else { (Get-Command python -ErrorAction Stop).Source }
        & $python -X utf8 "$PSScriptRoot\selfcheck.py"
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
}

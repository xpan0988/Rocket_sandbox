$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish src/Sim.Demo -c Release -r win-x86 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -o artifacts/console
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    Copy-Item -LiteralPath docs/trial.txt -Destination artifacts/console
    $report = & .\artifacts\console\Sim.Demo.exe --check
    $report
    if ($LASTEXITCODE -ne 0 -or $report[0] -notmatch 'X86$') { throw 'x86 flight check failed' }
    Compress-Archive -LiteralPath artifacts/console/Sim.Demo.exe, artifacts/console/demo.json, artifacts/console/stack.json, artifacts/console/trial.txt -DestinationPath artifacts/Console-win-x86.zip -Force
} finally {
    Pop-Location
}

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $version = ([xml](Get-Content -Raw Directory.Build.props)).Project.PropertyGroup.Version
    $archive = "artifacts/RocketSandbox-v$version-win-x86.zip"
    dotnet publish game -c Release -r win-x86 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -o artifacts/game
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    Copy-Item -LiteralPath docs/play.txt -Destination artifacts/game
    $exe = (Resolve-Path artifacts/game/RocketSandbox.exe).Path
    $check = Start-Process -FilePath $exe -WorkingDirectory (Resolve-Path artifacts).Path -ArgumentList '--preview' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode -ne 0) { throw 'Graphical smoke test failed' }
    Compress-Archive -LiteralPath artifacts/game/RocketSandbox.exe, artifacts/game/demo.json, artifacts/game/stack.json, artifacts/game/play.txt -DestinationPath $archive -Force
    Get-FileHash -Algorithm SHA256 -LiteralPath $archive
} finally {
    Pop-Location
}

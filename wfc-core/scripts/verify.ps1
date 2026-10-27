param([ValidateRange(1, 10000)][int]$Seeds = 256)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
Push-Location $taskRoot
try {
    New-Item -ItemType Directory -Path artifacts -Force | Out-Null
    dotnet build SealedGod.Wfc.sln -c Release | Tee-Object -FilePath artifacts/build-release.txt
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
    dotnet tests/SealedGod.Wfc.Tests/bin/Release/net8.0/SealedGod.Wfc.Tests.dll --seeds $Seeds --report artifacts/test-results.txt
    if ($LASTEXITCODE -ne 0) { throw 'Automated tests failed.' }
    dotnet demo/SealedGod.Wfc.Demo/bin/Release/net8.0/SealedGod.Wfc.Demo.dll --seed 4480 | Tee-Object -FilePath artifacts/demo-seed-4480.txt
    if ($LASTEXITCODE -ne 0) { throw 'Default demo failed.' }
} finally { Pop-Location }

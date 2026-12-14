<#
.SYNOPSIS
    The local gate for SharpCorePDF: one command instead of the prose in README.md.

.DESCRIPTION
    Build, test and mutate are what a change is held to, and this script runs the same commands ci.yml runs, so a
    local run and a workflow cannot drift. `Verify` (the default) builds with zero warnings, runs both test legs
    (net11.0, and net10.0 with a runtime identifier the app host needs), and runs the examples. `Mutate` runs a
    changed-only Stryker reading over the files you name and prints the same summary mutation.yml writes.
    `Measure` writes the default merge table as JSON, for the before/after comparison docs/measurements.md
    describes. `Xlsx` runs the XLSX font-adapter proof (specs/008-xlsx-font-metrics) and its independent
    openpyxl reader.

    SonarCloud and CodeQL are not here on purpose: they need tokens and a server, and a local skip proves nothing.

.EXAMPLE
    ./build.ps1
    ./build.ps1 -Target Test
    ./build.ps1 -Target Mutate -Scope "**/Jbig2Segments.cs"
    ./build.ps1 -Target Measure
    ./build.ps1 -Target Xlsx
#>
[CmdletBinding()]
param(
    [ValidateSet('Verify', 'Build', 'Test', 'Mutate', 'Measure', 'Xlsx')]
    [string]$Target = 'Verify',

    [string]$Configuration = 'Release',

    # A glob for `Mutate`, e.g. "**/PdfImageFilters.cs". Required by that target and ignored by the others.
    [string]$Scope
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$solution = Join-Path $root 'SharpCorePDF.slnx'
$tests = Join-Path $root 'tests/SharpCorePDF.Tests/SharpCorePDF.Tests.csproj'
$examples = Join-Path $root 'examples/SharpCorePDF.Examples'

function Get-Rid {
    # The net10.0 test leg needs a RID on some SDK builds (the app host is skipped without one).
    if ($env:OS -eq 'Windows_NT') { return 'win-x64' }

    $os = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform
    if ($os.Invoke([System.Runtime.InteropServices.OSPlatform]::OSX)) { return 'osx-x64' }

    return 'linux-x64'
}

function Invoke-Build {
    Write-Host "== build ($Configuration) ==" -ForegroundColor Cyan

    # 2>&1 so a diagnostic the compiler writes to stderr is counted, not just the ones on stdout.
    $output = & dotnet build $solution -c $Configuration 2>&1
    $output | ForEach-Object { $_.ToString() }

    if ($LASTEXITCODE -ne 0) { throw "the build failed" }

    # The bar is zero (contribution rule VI). A line reads "... : warning CS1234: message"; the summary line
    # "0 Warning(s)" has a capital W and does not match.
    $warnings = @($output | Select-String -Pattern 'warning [A-Z]+\d+').Count
    if ($warnings -gt 0) { throw "$warnings build warning(s): the bar is zero (contribution rule VI)" }

    Write-Host "build: 0 warnings" -ForegroundColor Green
}

function Invoke-Test {
    Write-Host '== tests: net11.0 ==' -ForegroundColor Cyan
    & dotnet test $tests -c $Configuration -p:TargetFramework=net11.0
    if ($LASTEXITCODE -ne 0) { throw 'the net11.0 tests failed' }

    $rid = Get-Rid
    Write-Host "== tests: net10.0 ($rid) ==" -ForegroundColor Cyan
    & dotnet test $tests -c $Configuration -p:TargetFramework=net10.0 -r $rid
    if ($LASTEXITCODE -ne 0) { throw 'the net10.0 tests failed' }
}

function Invoke-Examples {
    Write-Host '== examples ==' -ForegroundColor Cyan
    & dotnet run --project $examples -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'the examples failed' }
}

function Invoke-Mutate {
    if ([string]::IsNullOrWhiteSpace($Scope)) {
        throw "Mutate needs -Scope <glob>, for example -Scope '**/Jbig2Segments.cs'"
    }

    # Stryker can pick Visual Studio's MSBuild and then fail to compile mutants; name the SDK's copy (README ->
    # Building and testing, docs/mutation-testing.md).
    if ($env:OS -eq 'Windows_NT') {
        $sdk = (& dotnet --version).Trim()
        $env:MSBUILD_EXE_PATH = Join-Path $env:ProgramFiles "dotnet\sdk\$sdk\MSBuild.dll"
    }

    & dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed' }

    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $output = Join-Path $root "artifacts/mutation/$stamp"

    & dotnet stryker --config-file stryker-config.json --solution $solution --since:main --mutate $Scope --output $output

    # break-at is 0, so a non-zero exit is Stryker unable to finish, never "the score dropped".
    if ($LASTEXITCODE -ne 0) { Write-Warning "stryker exited $LASTEXITCODE (it could not finish; see the log above)" }

    $report = Join-Path $output 'reports/mutation-report.json'
    if (Test-Path $report) {
        & python (Join-Path $root 'docs/tools/mutation-summary.py') $report --detail
    }
}

function Invoke-Measure {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $output = Join-Path $root "artifacts/measure/$stamp.json"
    New-Item -ItemType Directory -Force (Split-Path -Parent $output) | Out-Null

    Write-Host "== measure -> $output ==" -ForegroundColor Cyan
    & dotnet run --project (Join-Path $root 'tools/SharpCorePDF.Measure') -c $Configuration -- --json $output
    if ($LASTEXITCODE -ne 0) { throw 'the measurement failed' }

    Write-Host 'compare with another run:' -ForegroundColor Cyan
    Write-Host "  python docs/tools/compare-measurements.py <baseline>.json $output"
}

function Invoke-Xlsx {
    Write-Host '== xlsx font adapter ==' -ForegroundColor Cyan
    $output = Join-Path $root 'artifacts/xlsx'
    $prototype = Join-Path $root 'artifacts/xlsx-openxml'

    # The dependency guard reads every shipped project's obj/project.assets.json, including the entry point
    # package the examples do not reference; restore the solution first so the target works on a clean checkout.
    & dotnet restore $solution
    if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed' }

    & dotnet run --project (Join-Path $root 'examples/SharpCorePDF.XlsxFontAdapter') -c $Configuration -- $output
    if ($LASTEXITCODE -ne 0) { throw 'the XLSX adapter verification failed' }

    & uv run --with openpyxl python (Join-Path $root 'docs/tools/validate-xlsx.py') $output
    if ($LASTEXITCODE -ne 0) { throw 'the XLSX independent reader failed' }

    Write-Host '== xlsx openxml prototype ==' -ForegroundColor Cyan
    & dotnet run --project (Join-Path $root 'examples/SharpCorePDF.XlsxOpenXmlPrototype') -c $Configuration -- $prototype
    if ($LASTEXITCODE -ne 0) { throw 'the OpenXML prototype failed' }

    & uv run --with openpyxl python (Join-Path $root 'docs/tools/validate-xlsx.py') $prototype
    if ($LASTEXITCODE -ne 0) { throw 'the OpenXML prototype independent reader failed' }

    & python (Join-Path $root 'docs/tools/check-xlsx-dependencies.py')
    if ($LASTEXITCODE -ne 0) { throw 'the dependency guard failed' }

    & python (Join-Path $root 'docs/tools/check-xlsx-dependencies.py') --m2
    if ($LASTEXITCODE -ne 0) { throw 'the M2 dependency claim failed' }
}

Write-Host "SharpCorePDF gate: $Target" -ForegroundColor Cyan

Push-Location $root
try {
    if ($Target -eq 'Mutate') {
        Invoke-Mutate
        return
    }

    & dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed' }

    switch ($Target) {
        'Build' { Invoke-Build }
        'Test' { Invoke-Test }
        'Verify' { Invoke-Build; Invoke-Test; Invoke-Examples }
        'Measure' { Invoke-Measure }
        'Xlsx' { Invoke-Xlsx }
    }

    Write-Host "gate passed: $Target" -ForegroundColor Green
}
finally {
    Pop-Location
}

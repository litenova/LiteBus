[CmdletBinding()]
param(
    [string] $OutputDirectory = "artifacts",
    [string] $Configuration = "Release",
    [string] $Version,
    [switch] $NoBuild,
    [switch] $NoRestore
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repositoryRoot "src"
$resolvedOutputDirectory = if ([IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory
}
else {
    Join-Path $repositoryRoot $OutputDirectory
}

New-Item -ItemType Directory -Force -Path $resolvedOutputDirectory | Out-Null

# Test support packages opt in with <IsPackable>true</IsPackable>; tests/Directory.Build.props defaults it to false.
$testingProjects = @(
    Get-ChildItem -LiteralPath (Join-Path $repositoryRoot "tests") -Recurse -Filter "*.csproj" -File |
        Where-Object { (Get-Content -LiteralPath $_.FullName -Raw) -match "<IsPackable>\s*true\s*</IsPackable>" }
)

$projects = @(
    Get-ChildItem -LiteralPath $sourceRoot -Recurse -Filter "*.csproj" -File
    $testingProjects
) | Sort-Object FullName

if ($projects.Count -eq 0) {
    throw "No source projects were found under '$sourceRoot'."
}

$throttle = [Math]::Max(2, [Environment]::ProcessorCount)
$commonArguments = @("--configuration", $Configuration, "--output", $resolvedOutputDirectory)
if ($NoBuild) { $commonArguments += "--no-build" }
if ($NoRestore) { $commonArguments += "--no-restore" }
if (-not [string]::IsNullOrWhiteSpace($Version)) { $commonArguments += "/p:Version=$Version" }

# Count the packages Test-Packages.ps1 expects: every packable source project plus the opt-in test support packages
# counted above. The single-graph pack below is trusted only when it produces exactly this many packages.
$expectedPackageCount = 0
foreach ($projectFile in $projects) {
    [xml] $projectXml = Get-Content -LiteralPath $projectFile.FullName -Raw
    $isPackableValue = @($projectXml.SelectNodes("/Project/PropertyGroup/IsPackable")) |
        ForEach-Object InnerText |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Select-Object -Last 1
    if (-not [string]::Equals($isPackableValue, "false", [StringComparison]::OrdinalIgnoreCase)) {
        $expectedPackageCount++
    }
}

# Pack the solution as one graph first: one MSBuild invocation packs each project once in dependency order with
# parallel nodes, instead of about a hundred dotnet processes each re-evaluating its project graph. The solution also
# holds sample, benchmark, and test projects, but those set IsPackable to false (the two opt-in test support packages
# set it to true), so the graph produces exactly the packages counted above. When that pack fails or produces a
# different count, fall back to the per-project parallel pack so a graph problem never blocks a pack.
$packedAsOneGraph = $false
$solutionPath = Join-Path $repositoryRoot "LiteBus.slnx"
if (Test-Path -LiteralPath $solutionPath -PathType Leaf) {
    Write-Host "Packing '$solutionPath' as one graph."
    & dotnet pack $solutionPath @commonArguments "/m:$throttle"
    if ($LASTEXITCODE -eq 0) {
        $producedPackages = @(Get-ChildItem -LiteralPath $resolvedOutputDirectory -Filter "*.nupkg" -File)
        if ($producedPackages.Count -eq $expectedPackageCount) {
            $packedAsOneGraph = $true
        }
        else {
            Write-Host "Single-graph pack produced $($producedPackages.Count) packages, expected $expectedPackageCount. Falling back to per-project packs."
        }
    }
    else {
        Write-Host "Single-graph pack failed with exit code $LASTEXITCODE. Falling back to per-project packs."
    }
}

if (-not $packedAsOneGraph) {
    # Pack in parallel: each call is mostly process start-up, so a sequential loop over about a hundred projects spends two
    # minutes waiting. A project that fails in parallel (for example a transient file lock on a shared reference) is retried
    # alone before the run fails.
    $failed = @(
        $projects | ForEach-Object -ThrottleLimit $throttle -Parallel {
            $output = & dotnet pack $_.FullName @using:commonArguments 2>&1
            if ($LASTEXITCODE -ne 0) {
                [pscustomobject]@{ Project = $_; Output = ($output -join [Environment]::NewLine) }
            }
            else {
                Write-Host "Packed $($_.BaseName)"
            }
        }
    )

    foreach ($failure in $failed) {
        Write-Host "Retrying $($failure.Project.BaseName) alone after a parallel failure:"
        Write-Host $failure.Output
        & dotnet pack $failure.Project.FullName @commonArguments

        if ($LASTEXITCODE -ne 0) {
            throw "Packing '$($failure.Project.FullName)' failed with exit code $LASTEXITCODE."
        }
    }

    Write-Host "Packed $($projects.Count) source projects into '$resolvedOutputDirectory'."
}
else {
    Write-Host "Packed $expectedPackageCount packages as one graph into '$resolvedOutputDirectory'."
}

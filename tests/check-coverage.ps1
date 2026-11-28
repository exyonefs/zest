param(
    [string] $Report = "",
    [double] $MinimumLineRate = 0.80,
    [string] $ScopeFile = (Join-Path $PSScriptRoot "coverage-scope.txt")
)

$ErrorActionPreference = "Stop"

if (-not $Report) {
    $searchRoots = @(
        (Join-Path $PSScriptRoot "Zest.Compiler.Tests/TestResults"),
        (Join-Path $PSScriptRoot "../artifacts/test-results"),
        (Join-Path $PSScriptRoot "../TestResults")
    )
    $reports = @()
    foreach ($root in $searchRoots) {
        $reports += @(Get-ChildItem $root -Recurse -Filter coverage.cobertura.xml -ErrorAction SilentlyContinue)
    }
    if ($reports.Count -eq 0) {
        Write-Error "No coverage.cobertura.xml found. Run dotnet test with --collect:'XPlat Code Coverage' first."
        exit 2
    }
    $Report = ($reports | Sort-Object LastWriteTime -Descending)[0].FullName
}

if (-not (Test-Path $Report)) { Write-Error "Coverage report not found: $Report"; exit 2 }
if (-not (Test-Path $ScopeFile)) { Write-Error "Coverage scope file not found: $ScopeFile"; exit 2 }

$patterns = @(Get-Content $ScopeFile | Where-Object { $_ -and -not $_.StartsWith("#") })
[xml] $coverage = Get-Content $Report

$coveredLines = 0
$totalLines = 0
$fileStats = @{}

foreach ($class in $coverage.coverage.packages.package.classes.class) {
    $file = ($class.GetAttribute("filename") -replace "/", "\")
    $srcMarker = "\src\"
    $markerIndex = $file.IndexOf($srcMarker)
    if ($markerIndex -ge 0) { $file = $file.Substring($markerIndex + $srcMarker.Length) }
    $inScope = $false
    foreach ($pattern in $patterns) {
        if ($file -like $pattern.Trim()) { $inScope = $true; break }
    }
    if (-not $inScope -or $null -eq $class.lines) { continue }

    foreach ($line in $class.lines.line) {
        if ($null -eq $line) { continue }
        $totalLines++
        if ([int] $line.GetAttribute("hits") -gt 0) { $coveredLines++ }
    }

    $lines = @($class.lines.line | Where-Object { $null -ne $_ })
    if ($lines.Count -eq 0) { continue }
    $fileCovered = @($lines | Where-Object { [int] ($_.GetAttribute("hits")) -gt 0 }).Count
    if (-not $fileStats.ContainsKey($file)) { $fileStats[$file] = @(0, 0) }
    $stats = $fileStats[$file]
    $newCovered = [int] $stats[0] + [int] $fileCovered
    $newTotal = [int] $stats[1] + [int] $lines.Count
    $fileStats[$file] = @($newCovered, $newTotal)
}

if ($totalLines -eq 0) { Write-Error "No instrumented lines matched the coverage scope."; exit 2 }

$rate = $coveredLines / $totalLines
Write-Host "Coverage scope: $($patterns.Count) file patterns ($ScopeFile)"
Write-Host ("Core module line coverage: {0}/{1} ({2:P2})" -f $coveredLines, $totalLines, $rate)
Write-Host ("Required minimum: {0:P0}" -f $MinimumLineRate)

$weakest = $fileStats.GetEnumerator() |
    Where-Object { $_.Value[1] -ge 10 } |
    Sort-Object -Property { $_.Value[0] / $_.Value[1] } |
    Select-Object -First 5
foreach ($entry in $weakest) {
    $fileRate = $entry.Value[0] / $entry.Value[1]
    Write-Host ("  {0,-58} {1,5}/{2,5} {3,7:P1}" -f $entry.Key, $entry.Value[0], $entry.Value[1], $fileRate)
}

if ($rate + 1e-9 -lt $MinimumLineRate) {
    Write-Error ("Coverage gate failed: {0:P2} < {1:P0}" -f $rate, $MinimumLineRate)
    exit 1
}

Write-Host "Coverage gate passed."
exit 0

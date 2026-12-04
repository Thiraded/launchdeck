param(
    [string]$Branch = "main",
    [switch]$SelectBranch,
    [switch]$NoLaunch,
    [switch]$Force,
    [int]$WaitForPid = 0
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\LaunchDeck.UI\LaunchDeck.UI.csproj"
$exePath = Join-Path $repoRoot "src\LaunchDeck.UI\bin\Release\net11.0-windows\LaunchDeck.UI.exe"

if ($WaitForPid -gt 0) {
    Write-Host "Waiting for LaunchDeck process (PID $WaitForPid) to exit..."
    for ($i = 0; $i -lt 30; $i++) {
        $proc = Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue
        if ($null -eq $proc) {
            break
        }
        Start-Sleep -Milliseconds 500
    }
}

Write-Host "Fetching latest branches from origin..."
git -C $repoRoot fetch origin --prune
if ($LASTEXITCODE -ne 0) {
    throw "git fetch origin --prune failed with exit code $LASTEXITCODE"
}

if ($SelectBranch) {
    $rawRefs = git -C $repoRoot for-each-ref --format="%(refname:short)" refs/remotes/origin
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to list remote branches."
    }

    $branches = @()
    foreach ($ref in $rawRefs) {
        $name = $ref -replace '^origin/', ''
        if ([string]::IsNullOrWhiteSpace($name) -or $name -eq "HEAD" -or $name -eq "origin") {
            continue
        }
        $branches += $name
    }

    if ($branches.Count -eq 0) {
        throw "No remote branches found under origin."
    }

    Write-Host ""
    Write-Host "Available remote branches:"
    for ($idx = 0; $idx -lt $branches.Count; $idx++) {
        Write-Host ("  [{0}] {1}" -f ($idx + 1), $branches[$idx])
    }
    $choice = Read-Host "Select branch number (Enter for '$Branch')"
    if (-not [string]::IsNullOrWhiteSpace($choice)) {
        $parsedIndex = 0
        if (-not [int]::TryParse($choice.Trim(), [ref]$parsedIndex) -or $parsedIndex -lt 1 -or $parsedIndex -gt $branches.Count) {
            throw "Invalid branch selection: '$choice'"
        }
        $Branch = $branches[$parsedIndex - 1]
    }
}

$dirty = git -C $repoRoot status --porcelain
if ($LASTEXITCODE -ne 0) {
    throw "git status failed."
}
if (-not [string]::IsNullOrWhiteSpace(($dirty -join "")) -and -not $Force) {
    throw "Working tree has uncommitted changes. Commit/stash them first, or re-run with -Force."
}

Write-Host "Updating branch '$Branch'..."
git -C $repoRoot show-ref --verify --quiet "refs/heads/$Branch"
$hasLocalBranch = ($LASTEXITCODE -eq 0)

if ($hasLocalBranch) {
    git -C $repoRoot checkout $Branch
    if ($LASTEXITCODE -ne 0) {
        throw "git checkout $Branch failed."
    }

    if ($Force) {
        git -C $repoRoot reset --hard "origin/$Branch"
        if ($LASTEXITCODE -ne 0) {
            throw "git reset --hard origin/$Branch failed."
        }
    }
    else {
        git -C $repoRoot pull --ff-only origin $Branch
        if ($LASTEXITCODE -ne 0) {
            throw "git pull --ff-only origin $Branch failed."
        }
    }
}
else {
    git -C $repoRoot checkout -b $Branch --track "origin/$Branch"
    if ($LASTEXITCODE -ne 0) {
        throw "git checkout -b $Branch --track origin/$Branch failed."
    }
}

$runningDecks = Get-Process -Name "LaunchDeck.UI" -ErrorAction SilentlyContinue | Where-Object {
    $_.Id -gt 4 -and $_.Path -and $_.Path.StartsWith($repoRoot, [System.StringComparison]::OrdinalIgnoreCase)
}
foreach ($proc in $runningDecks) {
    Write-Host "Closing running LaunchDeck.UI (PID $($proc.Id), Path: $($proc.Path))..."
    try {
        if ($proc.MainWindowHandle -ne [IntPtr]::Zero) {
            $proc.CloseMainWindow() | Out-Null
            $null = $proc.WaitForExit(3000)
        }
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force
        }
    }
    catch {
        Write-Warning "Failed to close PID $($proc.Id): $_"
    }
}
if ($runningDecks) {
    Start-Sleep -Milliseconds 500
}

Write-Host "Building LaunchDeck.UI (Release)..."
dotnet build $csprojPath -c Release
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path $exePath)) {
    throw "Expected Release executable not found at $exePath"
}

Write-Host "Build succeeded: $exePath"

if (-not $NoLaunch) {
    Write-Host "Launching LaunchDeck..."
    Start-Process -FilePath $exePath -WorkingDirectory $repoRoot
}

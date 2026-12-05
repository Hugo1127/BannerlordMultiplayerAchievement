param(
    [switch]$SyncLib,
    [string]$ServerBin = "",
    [string]$DotnetRoot = "",
    [string]$DotnetRuntimeVersion = ""
)

$ErrorActionPreference = "Stop"

$ModName = "MountedArcheryTweaks"
$ModRoot = $PSScriptRoot
if ([string]::IsNullOrEmpty($ModRoot)) {
    $ModRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
}
$RepoRoot = Split-Path -Parent (Split-Path -Parent $ModRoot)
$SrcDir = Join-Path $ModRoot "src"
$LibDir = Join-Path $RepoRoot "lib"
$ModuleDir = Join-Path (Join-Path $RepoRoot "bin") $ModName
$DllDir = Join-Path $ModuleDir "bin\Win64_Shipping_Server"
$Dll = Join-Path $DllDir "$ModName.dll"

function Resolve-ServerBin {
    if (-not [string]::IsNullOrEmpty($ServerBin)) { return $ServerBin }
    return (Join-Path (Split-Path -Parent $RepoRoot) "bin\Win64_Shipping_Server")
}

function Update-Lib {
    $source = Resolve-ServerBin
    if (-not (Test-Path $source)) {
        throw "Server bin folder not found: $source (use -ServerBin to override)"
    }
    $serverDlls = @(Get-ChildItem $source -Filter "TaleWorlds*.dll")
    if ($serverDlls.Count -eq 0) {
        throw "No TaleWorlds*.dll found in $source (use -ServerBin to override)"
    }

    New-Item -ItemType Directory -Force -Path $LibDir | Out-Null
    $copied = 0
    foreach ($serverDll in $serverDlls) {
        $dest = Join-Path $LibDir $serverDll.Name
        if (Test-Path $dest) {
            $existing = Get-Item $dest
            if ($existing.Length -eq $serverDll.Length -and $existing.LastWriteTimeUtc -eq $serverDll.LastWriteTimeUtc) {
                continue
            }
        }
        Copy-Item $serverDll.FullName $dest -Force
        $copied++
    }
    Write-Host ("lib        : {0}" -f $LibDir)
    Write-Host ("references : {0} TaleWorlds*.dll ({1} refreshed)" -f $serverDlls.Count, $copied)
}

function Resolve-DotnetRoot {
    param([string]$Explicit)

    $candidates = @()
    if (-not [string]::IsNullOrEmpty($Explicit)) {
        $candidates += $Explicit
    } else {
        if ($env:DOTNET_ROOT) { $candidates += $env:DOTNET_ROOT }
        $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
        if ($cmd -and $cmd.Source) { $candidates += (Split-Path -Parent $cmd.Source) }
        if ($env:ProgramFiles) { $candidates += (Join-Path $env:ProgramFiles "dotnet") }
        if (${env:ProgramFiles(x86)}) { $candidates += (Join-Path ${env:ProgramFiles(x86)} "dotnet") }
        if ($env:LOCALAPPDATA) { $candidates += (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet") }
    }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path (Join-Path $candidate "sdk"))) { return $candidate }
    }
    if (-not [string]::IsNullOrEmpty($Explicit)) {
        throw "dotnet SDK folder not found: $Explicit\sdk"
    }
    throw "dotnet SDK not found; use -DotnetRoot (tried: $($candidates -join '; '))"
}

function Resolve-RuntimeDir {
    param([string]$Root, [string]$Version)

    $runtimeRoot = Join-Path $Root "shared\Microsoft.NETCore.App"
    if (-not (Test-Path $runtimeRoot)) {
        throw "dotnet shared runtime folder not found: $runtimeRoot (install the .NET 8 runtime)"
    }
    $dirs = @(Get-ChildItem $runtimeRoot -Directory | Where-Object { $_.Name -like "8.0.*" })
    if (-not [string]::IsNullOrEmpty($Version)) {
        $dirs = @($dirs | Where-Object { $_.Name -eq $Version })
    }
    $dir = $dirs | Sort-Object Name -Descending | Select-Object -First 1
    if (-not $dir) {
        throw "No .NET 8 runtime found under $runtimeRoot (use -DotnetRuntimeVersion to override)"
    }
    return $dir
}

function Get-RuntimeRefs {
    param([string]$RuntimeDir)

    $refs = New-Object System.Collections.Generic.List[string]
    Get-ChildItem $RuntimeDir -Filter *.dll |
        Where-Object { $_.Name -notlike "*Native*" -and ($_.Name -like "System.*.dll" -or $_.Name -in @("mscorlib.dll", "netstandard.dll", "System.dll", "System.Core.dll")) } |
        ForEach-Object { $refs.Add("-r:`"$($_.FullName)`"") }
    return $refs
}

if (-not (Test-Path $SrcDir)) {
    throw "Source folder not found: $SrcDir"
}
$subModuleXml = Join-Path $SrcDir "SubModule.xml"
if (-not (Test-Path $subModuleXml)) {
    throw "SubModule.xml not found in $SrcDir"
}

$sources = @(Get-ChildItem $SrcDir -Filter *.cs -File -Recurse | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) {
    throw "No .cs sources found in $SrcDir"
}

$declaredDlls = @(Select-String -Path $subModuleXml -Pattern '<DLLName\s+value\s*=\s*"([^"]+)"' -AllMatches |
    ForEach-Object { $_.Matches } |
    ForEach-Object { $_.Groups[1].Value } |
    Select-Object -Unique)
if ($declaredDlls.Count -gt 0 -and -not ($declaredDlls -contains "$ModName.dll")) {
    throw "SubModule.xml declares DLLName '$($declaredDlls -join ', ')' but this script builds $ModName.dll"
}

$libDlls = @(Get-ChildItem $LibDir -Filter *.dll -ErrorAction SilentlyContinue)
if ($SyncLib -or -not [string]::IsNullOrEmpty($ServerBin) -or $libDlls.Count -eq 0) {
    if (-not $SyncLib -and [string]::IsNullOrEmpty($ServerBin)) {
        Write-Host "lib is empty, copying TaleWorlds*.dll from the server bin folder..."
    }
    Update-Lib
    $libDlls = @(Get-ChildItem $LibDir -Filter *.dll)
}
if ($libDlls.Count -eq 0) {
    throw "No reference DLLs in $LibDir (run this script with -SyncLib to copy them from the server)"
}

$foundDotnetRoot = Resolve-DotnetRoot -Explicit $DotnetRoot
$dotnetExe = Join-Path $foundDotnetRoot "dotnet.exe"
if (-not (Test-Path $dotnetExe)) { $dotnetExe = Join-Path $foundDotnetRoot "dotnet" }
if (-not (Test-Path $dotnetExe)) {
    throw "dotnet executable not found under $foundDotnetRoot"
}

$csc = Get-ChildItem (Join-Path $foundDotnetRoot "sdk") -Directory |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName "Roslyn\bincore\csc.dll" } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
if (-not $csc) {
    throw "Roslyn csc.dll not found under $foundDotnetRoot (use -DotnetRoot to override)"
}

$runtimeDir = Resolve-RuntimeDir -Root $foundDotnetRoot -Version $DotnetRuntimeVersion

$refs = New-Object System.Collections.Generic.List[string]
foreach ($ref in (Get-RuntimeRefs -RuntimeDir $runtimeDir.FullName)) { $refs.Add($ref) }
foreach ($libDll in ($libDlls | Sort-Object Name)) { $refs.Add("-r:`"$($libDll.FullName)`"") }
if ($refs.Count -lt 10) {
    throw "Unexpected reference count ($($refs.Count)); check $LibDir and the .NET runtime"
}

if (Test-Path $ModuleDir) {
    Remove-Item $ModuleDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $DllDir | Out-Null

$payload = @(Get-ChildItem $SrcDir -Recurse -File | Where-Object { $_.Extension -ne ".cs" } | Sort-Object FullName)
foreach ($file in $payload) {
    $relative = $file.FullName.Substring($SrcDir.Length).TrimStart("\")
    $dest = Join-Path $ModuleDir $relative
    $destDir = Split-Path -Parent $dest
    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    }
    Copy-Item $file.FullName $dest -Force
}

$cscArgs = @($csc, "-nologo", "-target:library", "-optimize+", "-nostdlib", "-out:`"$Dll`"") + $refs.ToArray() + $sources

Write-Host ("module     : {0}" -f $ModuleDir)
Write-Host ("payload    : {0} file(s) from src" -f $payload.Count)
Write-Host ("sources    : {0} *.cs" -f $sources.Count)
Write-Host ("dotnet     : {0}" -f $foundDotnetRoot)
Write-Host ("runtime    : {0}" -f $runtimeDir.Name)
Write-Host ("refs       : {0}" -f $refs.Count)
Write-Host ("dll        : {0}" -f $Dll)

& $dotnetExe @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host ""
Write-Host "Module ready: $ModuleDir"
Get-ChildItem $ModuleDir -Recurse -File | Sort-Object FullName | ForEach-Object {
    $relative = $_.FullName.Substring($ModuleDir.Length).TrimStart("\")
    Write-Host ("  {0}  ({1} bytes)" -f $relative, $_.Length)
}
Write-Host ""
Write-Host "Deploy: copy this folder to DedicatedServer\Modules\$ModName,"
Write-Host "        then add $ModName to the _MODULES_ list (after Multiplayer)."

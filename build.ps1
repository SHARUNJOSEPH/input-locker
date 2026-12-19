#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes Input Locker as a single self-contained Windows GUI executable.

.DESCRIPTION
    Produces exactly one file, dist\InputLocker.exe, with no console window and no
    runtime install required on the target machine. Fails loudly (non-zero exit) if:

      * dotnet publish fails,
      * dist\InputLocker.exe is missing,
      * any other .exe lands in dist (a stray console exe is exactly the "messy"
        output this rebuild exists to eliminate), or
      * the published exe is not a WINDOWS_GUI subsystem image.

.PARAMETER Version
    Optional. Stamps the assembly/file version, e.g. -Version 1.2.3.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Version 1.0.1
#>
[CmdletBinding()]
param(
    [Parameter()]
    [ValidatePattern('^\d+\.\d+\.\d+(\.\d+)?([-+][0-9A-Za-z.\-]+)?$')]
    [string]$Version
)

$ErrorActionPreference = "Stop"

$repoRoot   = $PSScriptRoot
$project    = Join-Path $repoRoot "src\InputLocker.App\InputLocker.App.csproj"
$distDir    = Join-Path $repoRoot "dist"
$targetExe  = Join-Path $distDir "InputLocker.exe"

if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    Write-Error "Project not found: $project"
    exit 1
}

Write-Host "== Input Locker v1 publish =="
Write-Host "Project: $project"
Write-Host "Output:  $distDir"
if ($Version) { Write-Host "Version: $Version" }

# Start from a clean dist so the "only one exe" check below is meaningful: any exe
# present afterwards was produced by this publish, not left over from an older run.
if (Test-Path -LiteralPath $distDir) {
    Write-Host "Cleaning previous dist..."
    Remove-Item -LiteralPath $distDir -Recurse -Force
}

$publishArgs = @(
    "publish", $project,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    # No debug symbols in the shipped folder: produces exactly one file (the exe).
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "--nologo",
    "-o", $distDir
)
if ($Version) {
    $publishArgs += "/p:Version=$Version"
}

Write-Host ""
Write-Host "> dotnet $($publishArgs -join ' ')"
Write-Host ""

Push-Location $repoRoot
try {
    & dotnet @publishArgs
    $publishExit = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($publishExit -ne 0) {
    Write-Error "dotnet publish failed with exit code $publishExit."
    exit $publishExit
}

if (-not (Test-Path -LiteralPath $targetExe -PathType Leaf)) {
    Write-Error "Publish reported success but $targetExe does not exist."
    exit 1
}

# --- Single executable check ------------------------------------------------
$exes = @(Get-ChildItem -LiteralPath $distDir -Filter "*.exe" -File -Recurse)
$stray = @($exes | Where-Object { $_.FullName -ne $targetExe })
if ($stray.Count -gt 0) {
    $names = ($stray | ForEach-Object { $_.FullName }) -join ", "
    Write-Error "Unexpected extra executable(s) in dist: $names"
    exit 1
}

# --- PE subsystem check: the exe must be a GUI image, never a console ---------
$subsystemName = $null
try {
    $bytes = [System.IO.File]::ReadAllBytes($targetExe)

    $peOffset = [System.BitConverter]::ToInt32($bytes, 0x3C)
    if ($peOffset -le 0 -or ($peOffset + 0x5C + 2) -gt $bytes.Length) {
        throw "Invalid PE offset ($peOffset)."
    }
    if ($bytes[$peOffset] -ne 0x50 -or $bytes[$peOffset + 1] -ne 0x45) {
        throw "Missing PE\0\0 signature."
    }

    # IMAGE_OPTIONAL_HEADER.Subsystem sits 0x5C bytes past the PE header for both
    # PE32 and PE32+ (0x18 COFF + 0x44 optional-header offset).
    $subsystem = [System.BitConverter]::ToUInt16($bytes, $peOffset + 0x5C)
    $subsystemName = switch ($subsystem) {
        2       { "WINDOWS_GUI" }
        3       { "WINDOWS_CUI" }
        default { "UNKNOWN ($subsystem)" }
    }

    if ($subsystem -ne 2) {
        Write-Error "$targetExe has PE subsystem '$subsystemName' (expected WINDOWS_GUI/2); it could open a console."
        exit 1
    }
}
catch {
    Write-Error "Could not read the PE subsystem from ${targetExe}: $($_.Exception.Message)"
    exit 1
}

# --- Result -----------------------------------------------------------------
$sizeMb = [math]::Round((Get-Item -LiteralPath $targetExe).Length / 1MB, 2)
$fileCount = @(Get-ChildItem -LiteralPath $distDir -File -Recurse).Count

Write-Host ""
Write-Host "== Build succeeded =="
Write-Host ("  {0}" -f $targetExe)
Write-Host ("  Size:            {0} MB" -f $sizeMb)
Write-Host ("  PE subsystem:    {0} (no console)" -f $subsystemName)
Write-Host ("  Files in dist:   {0} exe, {1} file(s) total" -f $exes.Count, $fileCount)
exit 0

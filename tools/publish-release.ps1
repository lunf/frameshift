[CmdletBinding()]
param(
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$artifactDirectory = Join-Path $repositoryRoot 'artifacts'
$releaseDirectory = Join-Path $artifactDirectory 'releases'
$workingDirectory = Join-Path $artifactDirectory ('.release-work-' + [Guid]::NewGuid().ToString('N'))
$protectedArtifactPaths = @()

function Remove-ManagedOutput([string]$Path) {
    $absolutePath = [IO.Path]::GetFullPath($Path).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if (-not [string]::Equals([IO.Path]::GetDirectoryName($absolutePath), $artifactDirectory, [StringComparison]::OrdinalIgnoreCase) -or
        -not $absolutePath.StartsWith($repositoryRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean an unmanaged directory: $absolutePath"
    }

    foreach ($protectedPath in $protectedArtifactPaths) {
        if ($protectedPath.StartsWith($absolutePath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'This output folder contains an active/startup executable or a private key file.'
        }
    }

    # Refuse junctions/symlinks, including parents, before any recursive removal.
    $ancestor = [IO.DirectoryInfo]::new($absolutePath)
    while ($null -ne $ancestor) {
        if (Test-Path -LiteralPath $ancestor.FullName) {
            $entry = Get-Item -LiteralPath $ancestor.FullName -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to clean through a linked directory: $($ancestor.FullName)"
            }
        }
        if ($ancestor.FullName -eq $repositoryRoot) { break }
        $ancestor = $ancestor.Parent
    }
    if (Test-Path -LiteralPath $absolutePath) {
        if (-not (Test-Path -LiteralPath $absolutePath -PathType Container)) { throw 'The managed output path must be a directory.' }
        $links = @(Get-ChildItem -LiteralPath $absolutePath -Recurse -Force |
            Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
        if ($links.Count -ne 0) { throw 'Refusing to recursively clean an output folder containing links.' }
        Remove-Item -LiteralPath $absolutePath -Recurse -Force
    }
}

function Get-ProtectedArtifactPaths {
    foreach ($process in Get-Process) {
        try {
            if ($process.Path -and $process.Path.StartsWith($artifactDirectory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
                $process.Path
            }
        }
        catch { } # Some system process paths cannot be inspected.
    }
    $runKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    try {
        $command = if ($null -ne $runKey) { $runKey.GetValue('FrameShift') -as [string] } else { $null }
        if ($command -match '^\s*"([^"]+)"' -or $command -match '^\s*(\S+)') {
            [Environment]::ExpandEnvironmentVariables($Matches[1])
        }
    }
    finally { if ($null -ne $runKey) { $runKey.Dispose() } }
    if (Test-Path -LiteralPath $artifactDirectory) {
        Get-ChildItem -LiteralPath $artifactDirectory -Recurse -File -Force |
            Where-Object { $_.Name -eq '.env' -or ($_.Name -like '.env.*' -and $_.Name -notlike '*.example') -or $_.Name -eq 'access-key.txt' } |
            ForEach-Object { $_.FullName }
    }
}

function Clear-OldArtifacts {
    if (-not (Test-Path -LiteralPath $artifactDirectory)) { return }
    foreach ($directory in Get-ChildItem -LiteralPath $artifactDirectory -Directory -Force) {
        if ($directory.FullName -in @($releaseDirectory, $workingDirectory)) { continue }
        try {
            Remove-ManagedOutput $directory.FullName
            Write-Output "Removed old artifacts: $($directory.Name)"
        }
        catch {
            Write-Warning "Kept artifacts/$($directory.Name): $($_.Exception.Message)"
        }
    }
}

$localDotnet = Join-Path $repositoryRoot '.dotnet/sdk10/dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { (Get-Command dotnet -ErrorAction Stop).Source }
[xml]$properties = Get-Content -LiteralPath (Join-Path $repositoryRoot 'Directory.Build.props') -Raw
$version = [string]$properties.Project.PropertyGroup.InformationalVersion
if ($version -notmatch '^\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?$') { throw 'The release version is invalid.' }
[xml]$project = Get-Content -LiteralPath (Join-Path $repositoryRoot 'FrameShift/FrameShift.csproj') -Raw
if ([string]$project.Project.PropertyGroup.TargetFramework -notmatch '^net(?<Major>\d+)\.\d+-windows') {
    throw 'Could not determine the desktop runtime version.'
}
$runtimeMajor = $Matches.Major
$environmentNames = @('DOTNET_CLI_HOME', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_GENERATE_ASPNET_CERTIFICATE')
$previousEnvironment = @{}
foreach ($name in $environmentNames) { $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name) }
$success = $false
$releasePrepared = $false
Push-Location -LiteralPath $repositoryRoot
try {
    $env:DOTNET_CLI_HOME = Join-Path $repositoryRoot '.dotnet/cli-release'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    & $dotnet --version
    if ($LASTEXITCODE -ne 0) { throw "Install a .NET $runtimeMajor SDK before building a release." }

    $protectedArtifactPaths = @(Get-ProtectedArtifactPaths)
    Remove-ManagedOutput $workingDirectory
    Clear-OldArtifacts
    Remove-ManagedOutput $releaseDirectory
    New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
    $releasePrepared = $true
    New-Item -ItemType Directory -Path $workingDirectory -Force | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $packages = @()

    foreach ($flavor in @('Standalone', 'Small')) {
        $standalone = $flavor -eq 'Standalone'
        $flavorDirectory = Join-Path $workingDirectory $flavor
        $outputDirectory = Join-Path $flavorDirectory 'publish'
        $arguments = @('publish', 'FrameShift/FrameShift.csproj', '-c', 'Release', '-r', 'win-x64',
            '--self-contained', $standalone.ToString().ToLowerInvariant(), '--artifacts-path', (Join-Path $flavorDirectory 'build'),
            '-p:PublishSingleFile=true', '-p:DebugType=None', '-p:DebugSymbols=false',
            '-p:BuildInParallel=false', '-p:UseSharedCompilation=false', '-o', $outputDirectory, '--nologo')
        if ($standalone) { $arguments += '-p:IncludeNativeLibrariesForSelfExtract=true' }
        if ($Offline) { $arguments += @('--ignore-failed-sources', '-p:NuGetAudit=false') }
        & $dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "$flavor release build failed. No release downloads will be retained." }

        $executable = Join-Path $outputDirectory 'FrameShift.exe'
        if (-not (Test-Path -LiteralPath $executable)) { throw 'The release executable is missing.' }
        $extraFiles = @(Get-ChildItem -LiteralPath $outputDirectory -Force | Where-Object { $_.Name -ne 'FrameShift.exe' })
        if ($extraFiles.Count -ne 0) { throw 'Unexpected publish files; refusing to create an incomplete single-file package.' }
        $metadata = [Diagnostics.FileVersionInfo]::GetVersionInfo($executable)
        if ($metadata.ProductVersion -ne $version) { throw 'The executable version does not match the release version.' }
        $suffix = if ($standalone) { 'Standalone-DotNET-Included' } else { "Small-Requires-DotNET-$runtimeMajor" }
        $name = "FrameShift-v$version-Windows-x64-$suffix.zip"
        $zipPath = Join-Path $workingDirectory $name
        $archive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
        try {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $executable, 'FrameShift.exe', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,
                (Join-Path $repositoryRoot '.env.local.example'), '.env.local.example', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
        finally { $archive.Dispose() }
        $packages += $zipPath
    }

    # Expose downloads only after both builds succeed. Never copy the private .env.local.
    foreach ($package in $packages) { Copy-Item -LiteralPath $package -Destination $releaseDirectory }
    $success = $true
    Write-Output "Release v$version ready. Only the current two ZIPs are in $releaseDirectory"
    Get-ChildItem -LiteralPath $releaseDirectory -File | Select-Object Name, Length
}
finally {
    try {
        if ($releasePrepared -and -not $success -and (Test-Path -LiteralPath $releaseDirectory)) {
            Remove-ManagedOutput $releaseDirectory
            New-Item -ItemType Directory -Path $releaseDirectory -Force | Out-Null
        }
        Remove-ManagedOutput $workingDirectory
    }
    finally {
        Pop-Location
        foreach ($name in $environmentNames) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name]) }
    }
}

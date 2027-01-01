[CmdletBinding()]
param(
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$outputDirectory = Join-Path $repositoryRoot 'artifacts/installer'
$workingDirectory = Join-Path ([IO.Path]::GetTempPath()) ('FrameShift-installer-' + [Guid]::NewGuid().ToString('N'))

function Find-InnoSetupCompiler {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($root in @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if (-not $root) { continue }
        foreach ($major in 7, 6) {
            $candidate = Join-Path $root "Inno Setup $major\ISCC.exe"
            if (Test-Path -LiteralPath $candidate) { return $candidate }
        }
    }
    throw 'Inno Setup was not found. Install it with "winget install JRSoftware.InnoSetup" or from https://jrsoftware.org/isdl.php, then run this script again.'
}

$compiler = Find-InnoSetupCompiler
$localDotnet = Join-Path $repositoryRoot '.dotnet/sdk10/dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { (Get-Command dotnet -ErrorAction Stop).Source }
[xml]$properties = Get-Content -LiteralPath (Join-Path $repositoryRoot 'Directory.Build.props') -Raw
$version = [string]$properties.Project.PropertyGroup.InformationalVersion
if ($version -notmatch '^\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?$') { throw 'The release version is invalid.' }

Push-Location -LiteralPath $repositoryRoot
try {
    $publishDirectory = Join-Path $workingDirectory 'publish'
    $arguments = @('publish', 'FrameShift/FrameShift.csproj', '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true', '--artifacts-path', (Join-Path $workingDirectory 'build'),
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None', '-p:DebugSymbols=false', '-o', $publishDirectory, '--nologo')
    if ($Offline) { $arguments += @('--ignore-failed-sources', '-p:NuGetAudit=false') }
    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'The app build failed. No installer was created.' }

    & $compiler '/Qp' "/DAppVersion=$version" "/DPublishDir=$publishDirectory" "/O$outputDirectory" 'installer/FrameShift.iss'
    if ($LASTEXITCODE -ne 0) { throw 'The installer build failed.' }
    $installer = Get-Item -LiteralPath (Join-Path $outputDirectory "FrameShift-v$version-Setup.exe")

    # Remove other versions only now, so a failed build never leaves the folder without an installer.
    Get-ChildItem -LiteralPath $outputDirectory -File -Filter 'FrameShift-v*-Setup.exe' |
        Where-Object { $_.Name -ne $installer.Name } |
        ForEach-Object {
            try {
                Remove-Item -LiteralPath $_.FullName -Force
                Write-Output "Removed old installer: $($_.Name)"
            }
            catch { Write-Warning "Could not remove an old installer: $($_.Exception.Message)" }
        }
    $installer | Select-Object FullName, Length
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $workingDirectory) { Remove-Item -LiteralPath $workingDirectory -Recurse -Force }
}

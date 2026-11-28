[CmdletBinding()]
param([string] $InstallerCompiler)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $project = 'src/Kolechko/Kolechko.csproj'
    $version = ([xml](Get-Content -Raw $project)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
        throw "Invalid project version: $version"
    }
    if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -cne "v$version") {
        throw "The release tag must match the project version v$version."
    }

    if (!$InstallerCompiler) {
        $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        $InstallerCompiler = if ($command) { $command.Source } else {
            Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
        }
    }
    if (!(Test-Path -LiteralPath $InstallerCompiler -PathType Leaf)) {
        throw 'Install Inno Setup 6, or pass -InstallerCompiler with the path to ISCC.exe.'
    }
    $build = Join-Path $root 'artifacts'
    $stage = Join-Path ([IO.Path]::GetTempPath()) ('kolechko-' + [guid]::NewGuid().ToString('N'))
    try {
        dotnet restore $project --locked-mode
        if ($LASTEXITCODE) { throw 'NuGet restore failed.' }
        dotnet publish $project -r win-x64 -c Release --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o $stage
        if ($LASTEXITCODE) { throw 'Publish failed.' }
        New-Item -Type Directory -Path $build -Force | Out-Null
        & $InstallerCompiler "/DAppVersion=$version" "/DPublishDir=$stage" "/O$build" 'packaging/installer.iss'
        if ($LASTEXITCODE) { throw 'Inno Setup failed.' }
        $setup = Get-Item "$build/Kolechko-Windows-x64-Setup.exe"
        $sha = (Get-FileHash -Algorithm SHA256 $setup.FullName).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText("$build/SHA256SUMS", "$sha  $($setup.Name)`n")
    }
    finally {
        if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    }
}
finally { Pop-Location }
